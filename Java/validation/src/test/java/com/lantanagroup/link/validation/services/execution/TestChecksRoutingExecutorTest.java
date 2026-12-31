package com.lantanagroup.link.validation.services.execution;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.validation.FhirValidator;
import ca.uhn.fhir.validation.IValidationContext;
import ca.uhn.fhir.validation.IValidatorModule;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.Patient;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.TimeUnit;

import static org.assertj.core.api.Assertions.assertThat;

class TestChecksRoutingExecutorTest {

    private final ExecutorService enginePool = Executors.newFixedThreadPool(1, r -> new Thread(r, "engine"));
    private final ExecutorService testChecksPool = Executors.newFixedThreadPool(1, r -> new Thread(r, "test-checks"));
    private final TestChecksRoutingExecutor executor = new TestChecksRoutingExecutor(enginePool, testChecksPool);
    private final ExecutorService caller = Executors.newSingleThreadExecutor();

    @AfterEach
    void close() {
        caller.shutdownNow();
        enginePool.shutdownNow();
        testChecksPool.shutdownNow();
    }

    private String threadUsed() throws Exception {
        return executor.submit(() -> Thread.currentThread().getName()).get(10, TimeUnit.SECONDS);
    }

    @Test
    @DisplayName("work goes to the engine's pool, and to the tests' pool from a thread that runs tests of checks")
    void routesByCaller() throws Exception {
        assertThat(threadUsed()).isEqualTo("engine");
        assertThat(caller.submit(() -> {
            TestChecksRoutingExecutor.markTestChecksThread();
            return threadUsed();
        }).get(10, TimeUnit.SECONDS)).isEqualTo("test-checks");
        assertThat(threadUsed()).as("marking one thread leaves the others as they were").isEqualTo("engine");
    }

    @Test
    @DisplayName("a test of checks that fills its pool does not hold up the engine")
    void doesNotHoldUpTheEngine() throws Exception {
        CountDownLatch release = new CountDownLatch(1);
        Future<?> stuck = caller.submit(() -> {
            TestChecksRoutingExecutor.markTestChecksThread();
            executor.submit(() -> release.await(30, TimeUnit.SECONDS));
            executor.submit(() -> release.await(30, TimeUnit.SECONDS));
        });
        stuck.get(10, TimeUnit.SECONDS);
        try {
            assertThat(threadUsed()).isEqualTo("engine");
        } finally {
            release.countDown();
        }
    }

    @Test
    @DisplayName("HAPI hands a bundle's entries over on the thread that asked for the validation, so they are routed too")
    void routesHapiBundleValidation() throws Exception {
        Set<String> threads = ConcurrentHashMap.newKeySet();
        FhirValidator validator = FhirContext.forR4Cached().newValidator();
        validator.registerValidatorModule(new IValidatorModule() {
            @Override
            public void validateResource(IValidationContext<IBaseResource> context) {
                threads.add(Thread.currentThread().getName());
            }
        });
        validator.setConcurrentBundleValidation(true);
        validator.setExecutorService(executor);
        Bundle bundle = new Bundle().setType(Bundle.BundleType.COLLECTION);
        bundle.addEntry().setResource(new Patient().setActive(true));
        bundle.addEntry().setResource(new Patient().setActive(false));

        validator.validateWithResult(bundle);
        assertThat(threads).contains("engine").doesNotContain("test-checks");

        threads.clear();
        caller.submit(() -> {
            TestChecksRoutingExecutor.markTestChecksThread();
            validator.validateWithResult(bundle);
        }).get(30, TimeUnit.SECONDS);
        assertThat(threads).contains("test-checks").doesNotContain("engine");
    }

    @Test
    @DisplayName("closing it closes the engine's pool and leaves the tests' pool, which it shares, open")
    void shutdown() {
        executor.shutdown();

        assertThat(executor.isShutdown()).isTrue();
        assertThat(enginePool.isShutdown()).isTrue();
        assertThat(testChecksPool.isShutdown()).isFalse();
    }
}
