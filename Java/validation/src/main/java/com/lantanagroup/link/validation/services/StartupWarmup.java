package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.configs.KafkaConfig;
import com.lantanagroup.link.validation.records.ShadowCompareEvent;
import ca.uhn.fhir.fhirpath.IFhirPath;
import ca.uhn.fhir.validation.FhirValidator;
import org.hl7.fhir.r4.model.Patient;
import org.hl7.fhir.r4.model.StringType;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.ObjectProvider;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.boot.context.event.ApplicationReadyEvent;
import org.springframework.context.event.EventListener;
import org.springframework.kafka.config.KafkaListenerEndpointRegistry;
import org.springframework.kafka.listener.ConcurrentMessageListenerContainer;
import org.springframework.kafka.listener.MessageListenerContainer;
import org.springframework.scheduling.concurrent.ThreadPoolTaskExecutor;
import org.springframework.stereotype.Component;

import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

/**
 * Warms the validators at startup and only then starts the Kafka listeners whose containers are created with
 * auto-start disabled (see {@code KafkaConfig}). Without this the first real patient after every deploy pays
 * for HAPI core-definition loading, snapshot generation, class loading and JIT while its bundle is on the heap.
 *
 * <p>The artifacts come first, and the listeners never start without them: loading takes as long as it takes, and
 * a failure fails startup. The rest only saves time, so a failure or a timeout there is logged and the listeners
 * start anyway.
 */
@Component
public class StartupWarmup {
    private static final Logger logger = LoggerFactory.getLogger(StartupWarmup.class);

    /** How long the listeners wait for the warm-up that follows loading the artifacts. */
    static final long WARMUP_TIMEOUT_SECONDS = 300;

    private final ArtifactService artifactService;
    private final KafkaListenerEndpointRegistry listenerRegistry;
    private final ObjectProvider<ConcurrentMessageListenerContainer<String, ShadowCompareEvent>> shadowContainer;
    private final ObjectProvider<FhirValidator> rubricValidator;
    private final ObjectProvider<IFhirPath> fhirPath;
    private final ObjectProvider<ThreadPoolTaskExecutor> checkPool;
    private final boolean rubricEngineInUse;
    private final boolean parallelChecks;

    public StartupWarmup(
            ArtifactService artifactService,
            KafkaListenerEndpointRegistry listenerRegistry,
            ObjectProvider<ConcurrentMessageListenerContainer<String, ShadowCompareEvent>> shadowContainer,
            ObjectProvider<FhirValidator> rubricValidator,
            ObjectProvider<IFhirPath> fhirPath,
            @Qualifier("checkExecutorPool") ObjectProvider<ThreadPoolTaskExecutor> checkPool,
            @Value("${vaas.bridge.enabled:false}") boolean bridgeEnabled,
            @Value("${vaas.bridge.shadow-enabled:false}") boolean shadowEnabled,
            @Value("${vaas.checks.parallel:false}") boolean parallelChecks) {
        this.artifactService = artifactService;
        this.listenerRegistry = listenerRegistry;
        this.shadowContainer = shadowContainer;
        this.rubricValidator = rubricValidator;
        this.fhirPath = fhirPath;
        this.checkPool = checkPool;
        // The rubric engine runs live (bridge) or beside the legacy one (shadow). Both are read once at startup.
        this.rubricEngineInUse = bridgeEnabled || shadowEnabled;
        this.parallelChecks = parallelChecks;
    }

    @EventListener(ApplicationReadyEvent.class)
    public void warmThenStartListeners() {
        warmThenStartListeners(WARMUP_TIMEOUT_SECONDS);
    }

    // Package-private for testing.
    void warmThenStartListeners(long timeoutSeconds) {
        // On this thread and with no time limit: past one, the listeners would consume with no validation support.
        loadArtifacts();
        try {
            warmWithin(timeoutSeconds);
        } finally {
            startListeners();
        }
    }

    private void loadArtifacts() {
        try {
            artifactService.warmValidationSupport();
        } catch (Exception ex) {
            // fails startup, so the pod restarts instead of consuming with no validation support
            throw new ArtifactLoadFailed(ex);
        }
    }

    private void warmWithin(long timeoutSeconds) {
        ExecutorService executor = Executors.newSingleThreadExecutor(runnable -> {
            Thread thread = new Thread(runnable, "startup-warmup");
            thread.setDaemon(true);
            return thread;
        });
        try {
            CompletableFuture.runAsync(this::warm, executor).get(timeoutSeconds, TimeUnit.SECONDS);
        } catch (TimeoutException ex) {
            logger.warn("Startup warm-up did not finish within {}s; starting Kafka listeners anyway", timeoutSeconds);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            logger.warn("Startup warm-up interrupted; starting Kafka listeners anyway");
        } catch (Exception ex) {
            logger.warn("Startup warm-up failed; starting Kafka listeners anyway", ex);
        } finally {
            executor.shutdown();
        }
    }

    /** Loading the artifacts failed; startup must fail rather than consume without them. */
    static final class ArtifactLoadFailed extends IllegalStateException {
        ArtifactLoadFailed(Throwable cause) {
            super("Failed to load artifact validation support at startup", cause);
        }
    }

    private void warm() {
        // Each step stands alone: one failing must not skip the others.
        if (rubricEngineInUse) {
            step("rubric validator", this::warmRubricValidator);
            if (parallelChecks) {
                step("rubric check threads", this::warmCheckThreads);
            }
        }
        logger.info("Startup warm-up complete");
    }

    private interface WarmStep {
        void run() throws Exception;
    }

    private void step(String name, WarmStep step) {
        long start = System.nanoTime();
        try {
            step.run();
            logger.info("Warmed {} in {} ms", name, (System.nanoTime() - start) / 1_000_000);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            logger.warn("Warm-up of {} interrupted", name);
        } catch (Exception ex) {
            logger.warn("Warm-up of {} failed; continuing", name, ex);
        }
    }

    private void warmRubricValidator() {
        FhirValidator validator = rubricValidator.getIfAvailable();
        if (validator != null) {
            validator.validateWithResult(ValidationService.sampleBundle());
        }
    }

    /**
     * Starts every core thread of the check pool and evaluates one FHIRPath expression on each, so no
     * thread builds its FHIRPath engine (an index of every StructureDefinition) during a real evaluation.
     * The pool hands tasks straight to threads, so each task is held until all have started, which puts
     * one on every thread.
     */
    private void warmCheckThreads() throws Exception {
        ThreadPoolTaskExecutor pool = checkPool.getIfAvailable();
        IFhirPath path = fhirPath.getIfAvailable();
        if (pool == null || path == null) {
            return;
        }
        int threads = pool.getCorePoolSize();
        Patient patient = (Patient) ValidationService.sampleBundle().getEntryFirstRep().getResource();
        CountDownLatch allStarted = new CountDownLatch(threads);
        List<Future<?>> futures = new ArrayList<>();
        for (int i = 0; i < threads; i++) {
            futures.add(pool.submit(() -> {
                allStarted.countDown();
                try {
                    allStarted.await(30, TimeUnit.SECONDS);
                } catch (InterruptedException ex) {
                    Thread.currentThread().interrupt();
                    return;
                }
                path.evaluateFirst(patient, "name.family", StringType.class);
            }));
        }
        for (Future<?> future : futures) {
            future.get(60, TimeUnit.SECONDS);
        }
    }

    private void startListeners() {
        for (MessageListenerContainer container : listenerRegistry.getListenerContainers()) {
            start(container);
        }
        ConcurrentMessageListenerContainer<String, ShadowCompareEvent> shadow = shadowContainer.getIfAvailable();
        if (shadow != null) {
            start(shadow);
        }
    }

    // Only containers held back at startup (auto-start disabled); anything else is already running or was
    // stopped on purpose. The dead-letter containers also have auto-start disabled, but deliberately and for
    // good (KafkaConfig.validationRetryTopics explains why), so they are never started here.
    private void start(MessageListenerContainer container) {
        if (isDeadLetterContainer(container)) {
            return;
        }
        if (!container.isAutoStartup() && !container.isRunning()) {
            container.start();
            logger.info("Started Kafka listener container {}", container.getListenerId());
        }
    }

    static boolean isDeadLetterContainer(MessageListenerContainer container) {
        String id = container.getListenerId();
        return id != null && id.endsWith(KafkaConfig.DLT_SUFFIX);
    }
}
