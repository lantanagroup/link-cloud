package com.lantanagroup.link.validation.configs;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.context.support.DefaultProfileValidationSupport;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.fhirpath.IFhirPath;
import ca.uhn.fhir.rest.client.api.IRestfulClientFactory;
import ca.uhn.fhir.validation.FhirValidator;
import com.lantanagroup.link.validation.providers.ValidationCacheService;
import com.lantanagroup.link.validation.services.ArtifactService;
import com.lantanagroup.link.validation.services.ValidationService;
import com.lantanagroup.link.validation.hapi.AnalysisCachingWorkerContext;
import com.lantanagroup.link.validation.hapi.HapiFastPath;
import com.lantanagroup.link.validation.hapi.HapiSpeedups;
import com.lantanagroup.link.validation.services.execution.TestChecksRoutingExecutor;
import com.lantanagroup.link.validation.services.execution.ThreadLocalFhirPath;
import org.hl7.fhir.common.hapi.validation.support.CachingValidationSupport;
import org.hl7.fhir.common.hapi.validation.support.SnapshotGeneratingValidationSupport;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.hl7.fhir.common.hapi.validation.validator.FhirInstanceValidator;
import org.apache.http.HttpResponse;
import org.apache.http.client.HttpRequestRetryHandler;
import org.apache.http.client.ServiceUnavailableRetryStrategy;
import org.apache.http.client.config.RequestConfig;
import org.apache.http.impl.client.CloseableHttpClient;
import org.apache.http.impl.client.HttpClients;
import org.apache.http.impl.conn.PoolingHttpClientConnectionManager;
import org.apache.http.protocol.HttpContext;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;

import javax.net.ssl.SSLException;
import java.io.IOException;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;


@Configuration
public class FhirConfig {
    private static final Logger logger = LoggerFactory.getLogger(FhirConfig.class);

    // Raised from HAPI's default of 5000, as the legacy validator's chain is: the terminology set has 45k+ codes, and
    // with several rubrics in use answers were pushed out before the next evaluation needed them.
    static final int RUBRIC_CHAIN_CACHE_SIZE = 50_000;

    /**
     * Shared {@link FhirContext} whose REST clients retry transient failures (connection errors,
     * HTTP 429/5xx) so a brief terminology-service outage doesn't fail validation. 4xx responses
     * are never retried; retrying is safe because these calls are read-only.
     */
    @Bean
    public FhirContext fhirContext(
            @Value("${link.fhir-client-retry.max-attempts:5}") int maxAttempts,
            @Value("${link.fhir-client-retry.backoff-millis:5000}") long backoffMillis) {
        FhirContext fhirContext = FhirContext.forR4();
        fhirContext.getRestfulClientFactory().setHttpClient(buildHttpClient(maxAttempts, backoffMillis));
        logger.info("FHIR REST clients configured with transient-error retry: max {} attempts, {} ms backoff",
                maxAttempts, backoffMillis);
        return fhirContext;
    }

    /**
     * FHIRPath engine used by custom checks (e.g. {@code future-date}, {@code numeric-range})
     * to evaluate expressions against resources. Derived from the shared {@link FhirContext}.
     *
     * <p>FHIRPath is evaluated concurrently by the rubric check pool, and HAPI's engine is not
     * thread-safe, so each thread gets its own instance.
     */
    @Bean
    public IFhirPath fhirPath(FhirContext fhirContext,
                              ValidationSupportChain validationSupportChain,
                              com.lantanagroup.link.validation.services.execution.BundleReferenceResolver
                                      bundleReferenceResolver) {
        // Must happen before ThreadLocalFhirPath is constructed: its constructor eagerly builds one
        // engine via fhirContext.newFhirPath(), which reads whatever validation support is attached
        // to fhirContext at that moment. Without this, memberOf() and other terminology-aware FHIRPath
        // functions always see HAPI's default empty support and fail closed.
        fhirContext.setValidationSupport(validationSupportChain);
        IFhirPath fhirPath = new ThreadLocalFhirPath(fhirContext);
        fhirPath.setEvaluationContext(bundleReferenceResolver);
        return fhirPath;
    }
    /**
     * Validation support chain used by FHIR-conformance, terminology, and value-set checks.
     *
     * <p>Composed to be identical to the legacy validator's chain ({@link ValidationService}) so
     * both engines produce the same findings for the same payload: base FHIR definitions, the
     * artifact registry's IG packages (US Core, QI-Core, ...), snapshot generation, then the same
     * terminology supports via {@link ValidationService#loadTerminologyValidationSupport} — the
     * existence-gated remote terminology support (resolved from {@code link.fhir-terminology-service-url}
     * or {@code link.terminology-service-url}) followed by the in-memory fallbacks.
     */
    @Bean
    public ValidationSupportChain validationSupportChain(FhirContext fhirContext, LinkConfig linkConfig,
            ArtifactService artifactService, ValidationCacheService validationCacheService) {
        ValidationSupportChain chain = new ValidationSupportChain(
                ValidationSupportChain.CacheConfiguration.defaultValues().setCacheSize(RUBRIC_CHAIN_CACHE_SIZE),
                new DefaultProfileValidationSupport(fhirContext),
                new LazyArtifactValidationSupport(fhirContext, artifactService),
                new SnapshotGeneratingValidationSupport(fhirContext)
        );

        ValidationService.loadTerminologyValidationSupport(fhirContext, linkConfig, chain, validationCacheService);
        logger.info("Rubric-engine validation support chain composed to match legacy: DefaultProfile "
                + "-> Artifacts(IG packages) -> SnapshotGenerating -> [RemoteTerminology] -> CommonCodeSystems "
                + "-> InMemoryTerminology");
        return chain;
    }

    /**
     * Delegates conformance-resource lookups to {@link ArtifactService#getValidationSupport()}
     * at call time. Artifact support is rebuilt when artifacts are saved, deleted, or re-initialized
     * ({@code POST /api/validation/artifact/$initialize}), so holding a fixed instance in the
     * singleton chain could become stale. Resolving per call ensures the latest packages are used
     * while still benefiting from ArtifactService's internal caching.
     *
     * <p>Terminology questions ({@code isCodeSystemSupported}/{@code isValueSetSupported}) retain
     * the interface default of {@code false}, matching
     * {@link com.lantanagroup.link.validation.services.ArtifactValidationSupport}.
     */
    // Package-private for testing.
    static class LazyArtifactValidationSupport implements IValidationSupport {
        private final FhirContext fhirContext;
        private final ArtifactService artifactService;

        LazyArtifactValidationSupport(FhirContext fhirContext, ArtifactService artifactService) {
            this.fhirContext = fhirContext;
            this.artifactService = artifactService;
        }

        private IValidationSupport delegate() {
            try {
                return artifactService.getValidationSupport();
            } catch (IOException e) {
                throw new IllegalStateException("Failed to load artifact validation support", e);
            }
        }

        @Override
        public FhirContext getFhirContext() {
            return fhirContext;
        }

        @Override
        public String getName() {
            return "LazyArtifactValidationSupport";
        }

        @Override
        public IBaseResource fetchCodeSystem(String theSystem) {
            return delegate().fetchCodeSystem(theSystem);
        }

        @Override
        public IBaseResource fetchValueSet(String theValueSetUrl) {
            return delegate().fetchValueSet(theValueSetUrl);
        }

        @Override
        public IBaseResource fetchStructureDefinition(String theUrl) {
            return delegate().fetchStructureDefinition(theUrl);
        }

        @Override
        public <T extends IBaseResource> T fetchResource(Class<T> theClass, String theUri) {
            return delegate().fetchResource(theClass, theUri);
        }

        @Override
        public List<IBaseResource> fetchAllConformanceResources() {
            return delegate().fetchAllConformanceResources();
        }

        @Override
        public <T extends IBaseResource> List<T> fetchAllStructureDefinitions() {
            return delegate().fetchAllStructureDefinitions();
        }

        @Override
        public <T extends IBaseResource> List<T> fetchAllNonBaseStructureDefinitions() {
            return delegate().fetchAllNonBaseStructureDefinitions();
        }
    }

    /**
     * Threads the rubric engine's FHIR validators spread a bundle's entries over. Kept apart from the JVM's common
     * pool, which has one thread fewer than the CPU count (a single thread on a 2-vCPU pod) and is shared with every
     * parallel stream in the process, while these tasks block on remote terminology calls. The callers are
     * check-pool threads, never threads of this pool, so a validation waiting on its entries cannot deadlock it.
     * A validation $test-checks asks for uses {@link #testChecksExecutor} instead.
     */
    @Bean(name = "conformanceValidationExecutor", destroyMethod = "shutdown")
    public ExecutorService conformanceValidationExecutor(
            @Value("${vaas.checks.conformance-parallelism:4}") int conformanceParallelism,
            @Value("${vaas.checks.hapi-speedups:true}") boolean hapiSpeedups,
            @Qualifier("testChecksExecutor") ExecutorService testChecksExecutor) {
        logger.info("Rubric conformance validation runs on {} dedicated thread(s)",
                Math.max(1, conformanceParallelism));
        logHapiSpeedups(hapiSpeedups);
        // Only these threads and those of $test-checks use the speed-ups, so the legacy engine keeps HAPI's own
        // behaviour.
        return new TestChecksRoutingExecutor(
                daemonPool(conformanceParallelism, "rubric-conformance-", hapiSpeedups), testChecksExecutor);
    }

    /**
     * Threads the TERMINOLOGY and VALUESET checks look codes up on. Not shared with the conformance validation, whose
     * entries can keep every thread of its pool busy for seconds. A lookup $test-checks asks for uses
     * {@link #testChecksExecutor} instead.
     */
    @Bean(name = "terminologyLookupExecutor", destroyMethod = "shutdown")
    public ExecutorService terminologyLookupExecutor(
            @Value("${vaas.checks.terminology-parallelism:4}") int terminologyParallelism,
            @Qualifier("testChecksExecutor") ExecutorService testChecksExecutor) {
        return new TestChecksRoutingExecutor(
                daemonPool(terminologyParallelism, "rubric-terminology-", false), testChecksExecutor);
    }

    /**
     * Threads $test-checks validates a bundle's entries and looks codes up on, all its tests together, so that none
     * of them takes a thread the Kafka pipeline's evaluations use. One pool serves both: a lookup never waits for a
     * thread of it, as the calling thread does the lookups itself when none is free (CodeLookupWarmer).
     */
    @Bean(name = "testChecksExecutor", destroyMethod = "shutdown")
    public ExecutorService testChecksExecutor(
            @Value("${link.rubric.test-checks.parallelism:2}") int testChecksParallelism,
            @Value("${vaas.checks.hapi-speedups:true}") boolean hapiSpeedups) {
        return daemonPool(testChecksParallelism, "rubric-test-checks-work-", hapiSpeedups);
    }

    private static ExecutorService daemonPool(int threads, String namePrefix, boolean hapiSpeedups) {
        AtomicInteger threadIndex = new AtomicInteger();
        return Executors.newFixedThreadPool(Math.max(1, threads), runnable -> {
            Thread thread = new Thread(() -> {
                if (hapiSpeedups) {
                    HapiFastPath.enableOnThisThread();
                }
                runnable.run();
            }, namePrefix + threadIndex.incrementAndGet());
            thread.setDaemon(true);
            return thread;
        });
    }

    private static void logHapiSpeedups(boolean enabled) {
        if (!enabled) {
            logger.info("HAPI speed-ups are switched off (vaas.checks.hapi-speedups=false)");
            return;
        }
        for (HapiSpeedups.Status status : HapiSpeedups.statuses()) {
            if (status.applied()) {
                logger.info("HAPI speed-up in use: {}", status.name());
            } else if (status.fixedByHapi()) {
                logger.info("HAPI speed-up no longer needed: {}. {}", status.name(), status.detail());
            } else {
                logger.warn("HAPI speed-up not in use: {}. Rubric results are the same but validation is slower. {}",
                        status.name(), status.detail());
            }
        }
    }

    /**
     * FHIR instance validator used by the rubric execution engine's FHIR-conformance check executor.
     */
    @Bean
    public FhirValidator fhirValidator(FhirContext fhirContext, ValidationSupportChain validationSupportChain,
            @Qualifier("conformanceValidationExecutor") ExecutorService conformanceValidationExecutor,
            @Value("${vaas.checks.hapi-speedups:true}") boolean hapiSpeedups) {
        CachingValidationSupport cachingSupport = new CachingValidationSupport(validationSupportChain);
        FhirInstanceValidator instanceValidator = new FhirInstanceValidator(cachingSupport);
        if (hapiSpeedups) {
            instanceValidator.setWrappedWorkerContext(cachingSupport, new AnalysisCachingWorkerContext(cachingSupport));
        }
        instanceValidator.setAnyExtensionsAllowed(true);
        FhirValidator validator = fhirContext.newValidator();
        validator.registerValidatorModule(instanceValidator);
        validator.setConcurrentBundleValidation(true);
        validator.setExecutorService(conformanceValidationExecutor);
        return validator;
    }

    /**
     * Builds the HTTP client used by all HAPI REST clients, with HAPI's default pool/timeout
     * settings (bypassed when a custom client is supplied) plus retry of transient HTTP responses
     * and connection failures.
     */
    // Package-private for testing.
    static CloseableHttpClient buildHttpClient(int maxAttempts, long backoffMillis) {
        if (backoffMillis < 0) {
            throw new IllegalArgumentException("backoffMillis must be non-negative");
        }
        PoolingHttpClientConnectionManager connectionManager =
                new PoolingHttpClientConnectionManager(5000, TimeUnit.MILLISECONDS);
        connectionManager.setMaxTotal(IRestfulClientFactory.DEFAULT_POOL_MAX);
        connectionManager.setDefaultMaxPerRoute(IRestfulClientFactory.DEFAULT_POOL_MAX_PER_ROUTE);

        RequestConfig requestConfig = RequestConfig.custom()
                .setConnectTimeout(IRestfulClientFactory.DEFAULT_CONNECT_TIMEOUT)
                .setSocketTimeout(IRestfulClientFactory.DEFAULT_SOCKET_TIMEOUT)
                .setConnectionRequestTimeout(IRestfulClientFactory.DEFAULT_CONNECTION_REQUEST_TIMEOUT)
                .build();

        return HttpClients.custom()
                .setConnectionManager(connectionManager)
                .setDefaultRequestConfig(requestConfig)
                .setServiceUnavailableRetryStrategy(new TransientServerErrorRetryStrategy(maxAttempts, backoffMillis))
                .setRetryHandler(new TransientConnectionFailureRetryHandler(maxAttempts, backoffMillis))
                .disableCookieManagement()
                .build();
    }

    /**
     * Retries HTTP 429 and 5xx responses with fixed backoff; 2xx–4xx are never retried.
     */
    static class TransientServerErrorRetryStrategy implements ServiceUnavailableRetryStrategy {
        private final int maxAttempts;
        private final long backoffMillis;

        TransientServerErrorRetryStrategy(int maxAttempts, long backoffMillis) {
            this.maxAttempts = maxAttempts;
            this.backoffMillis = backoffMillis;
        }

        @Override
        public boolean retryRequest(HttpResponse response, int executionCount, HttpContext context) {
            int status = response.getStatusLine().getStatusCode();
            boolean transientFailure = status == 429 || status >= 500;
            boolean retry = transientFailure && executionCount < maxAttempts;
            if (retry) {
                logger.warn("Transient HTTP {} from FHIR server; attempt {}/{}, retrying in {} ms",
                        status, executionCount, maxAttempts, backoffMillis);
            } else if (transientFailure) {
                logger.warn("Transient HTTP {} from FHIR server; retries exhausted after {} attempts",
                        status, executionCount);
            }
            return retry;
        }

        @Override
        public long getRetryInterval() {
            return backoffMillis;
        }
    }

    /**
     * Retries connection-level I/O failures (connection refused, timeouts, unknown host) with fixed
     * backoff. Unknown host is included because a stopped container's DNS name stops resolving in
     * Docker networks. SSL failures are not retried — they indicate configuration problems, not a
     * transient outage.
     */
    static class TransientConnectionFailureRetryHandler implements HttpRequestRetryHandler {
        private final int maxAttempts;
        private final long backoffMillis;

        TransientConnectionFailureRetryHandler(int maxAttempts, long backoffMillis) {
            this.maxAttempts = maxAttempts;
            this.backoffMillis = backoffMillis;
        }

        @Override
        public boolean retryRequest(IOException exception, int executionCount, HttpContext context) {
            if (exception instanceof SSLException) {
                return false;
            }
            if (executionCount >= maxAttempts) {
                logger.warn("Connection failure ({}) from FHIR server; retries exhausted after {} attempts",
                        exception.toString(), executionCount);
                return false;
            }
            logger.warn("Connection failure ({}) from FHIR server; attempt {}/{}, retrying in {} ms",
                    exception.toString(), executionCount, maxAttempts, backoffMillis);
            try {
                Thread.sleep(backoffMillis);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                return false;
            }
            return true;
        }
    }
}
