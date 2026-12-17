package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.records.ShadowCompareEvent;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.ObjectProvider;
import org.springframework.boot.context.event.ApplicationReadyEvent;
import org.springframework.context.event.EventListener;
import org.springframework.kafka.config.KafkaListenerEndpointRegistry;
import org.springframework.kafka.listener.ConcurrentMessageListenerContainer;
import org.springframework.kafka.listener.MessageListenerContainer;
import org.springframework.stereotype.Component;

import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

/**
 * Warms the validators at startup and only then starts the Kafka listeners whose containers are created with
 * auto-start disabled (see {@code KafkaConfig}). Without this the first real patient after every deploy pays
 * for HAPI core-definition loading, snapshot generation, class loading and JIT while its bundle is on the heap.
 *
 * <p>Warm-up can never keep the service from consuming: a failure or a timeout is logged and the listeners
 * start anyway, in a {@code finally}.
 */
@Component
public class StartupWarmup {
    private static final Logger logger = LoggerFactory.getLogger(StartupWarmup.class);

    static final long WARMUP_TIMEOUT_SECONDS = 300;

    private final ArtifactService artifactService;
    private final ValidationService validationService;
    private final KafkaListenerEndpointRegistry listenerRegistry;
    private final ObjectProvider<ConcurrentMessageListenerContainer<String, ShadowCompareEvent>> shadowContainer;

    public StartupWarmup(
            ArtifactService artifactService,
            ValidationService validationService,
            KafkaListenerEndpointRegistry listenerRegistry,
            ObjectProvider<ConcurrentMessageListenerContainer<String, ShadowCompareEvent>> shadowContainer) {
        this.artifactService = artifactService;
        this.validationService = validationService;
        this.listenerRegistry = listenerRegistry;
        this.shadowContainer = shadowContainer;
    }

    @EventListener(ApplicationReadyEvent.class)
    public void warmThenStartListeners() {
        ExecutorService executor = Executors.newSingleThreadExecutor(runnable -> {
            Thread thread = new Thread(runnable, "startup-warmup");
            thread.setDaemon(true);
            return thread;
        });
        try {
            CompletableFuture.runAsync(this::warm, executor).get(WARMUP_TIMEOUT_SECONDS, TimeUnit.SECONDS);
        } catch (TimeoutException ex) {
            logger.warn("Startup warm-up did not finish within {}s; starting Kafka listeners anyway",
                    WARMUP_TIMEOUT_SECONDS);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            logger.warn("Startup warm-up interrupted; starting Kafka listeners anyway");
        } catch (Exception ex) {
            logger.warn("Startup warm-up failed; starting Kafka listeners anyway", ex);
        } finally {
            executor.shutdown();
            startListeners();
        }
    }

    private void warm() {
        try {
            artifactService.warmValidationSupport();
            validationService.warmUp();
            logger.info("Validator warm-up complete");
        } catch (Exception ex) {
            throw new IllegalStateException(ex);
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
    // stopped on purpose.
    private void start(MessageListenerContainer container) {
        if (!container.isAutoStartup() && !container.isRunning()) {
            container.start();
            logger.info("Started Kafka listener container {}", container.getListenerId());
        }
    }
}
