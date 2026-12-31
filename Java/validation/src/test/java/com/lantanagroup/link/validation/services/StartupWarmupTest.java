package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.fhirpath.IFhirPath;
import ca.uhn.fhir.validation.FhirValidator;
import com.lantanagroup.link.validation.records.ShadowCompareEvent;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.StringType;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.ObjectProvider;
import org.springframework.kafka.config.KafkaListenerEndpointRegistry;
import org.springframework.kafka.listener.ConcurrentMessageListenerContainer;
import org.springframework.kafka.listener.MessageListenerContainer;
import org.springframework.scheduling.concurrent.ThreadPoolTaskExecutor;

import java.util.List;
import java.util.Set;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.*;

class StartupWarmupTest {
    private final ArtifactService artifactService = mock(ArtifactService.class);
    private final KafkaListenerEndpointRegistry registry = mock(KafkaListenerEndpointRegistry.class);
    @SuppressWarnings("unchecked")
    private final ObjectProvider<ConcurrentMessageListenerContainer<String, ShadowCompareEvent>> shadowProvider =
            mock(ObjectProvider.class);
    private final FhirValidator rubricValidator = mock(FhirValidator.class);
    private final IFhirPath fhirPath = mock(IFhirPath.class);

    private final MessageListenerContainer heldBack =
            container(false, false, "org.springframework.kafka.KafkaListenerEndpointContainer#0");
    private final MessageListenerContainer alreadyRunning = container(true, true);
    // Built by the retry-topic configuration with auto-start off on purpose (KafkaConfig.validationRetryTopics).
    private final MessageListenerContainer deadLetter =
            container(false, false, "org.springframework.kafka.KafkaListenerEndpointContainer#0-Error");
    @SuppressWarnings("unchecked")
    private final ConcurrentMessageListenerContainer<String, ShadowCompareEvent> shadow =
            mock(ConcurrentMessageListenerContainer.class);

    private static MessageListenerContainer container(boolean autoStartup, boolean running) {
        return container(autoStartup, running, null);
    }

    private static MessageListenerContainer container(boolean autoStartup, boolean running, String id) {
        MessageListenerContainer container = mock(MessageListenerContainer.class);
        when(container.getListenerId()).thenReturn(id);
        when(container.isAutoStartup()).thenReturn(autoStartup);
        when(container.isRunning()).thenReturn(running);
        return container;
    }

    @SuppressWarnings("unchecked")
    private static <T> ObjectProvider<T> provider(T value) {
        ObjectProvider<T> provider = mock(ObjectProvider.class);
        when(provider.getIfAvailable()).thenReturn(value);
        return provider;
    }

    private StartupWarmup warmup(boolean bridge, boolean shadowEnabled, boolean parallel, ThreadPoolTaskExecutor pool) {
        when(registry.getListenerContainers()).thenReturn(List.of(heldBack, alreadyRunning, deadLetter));
        when(shadow.isAutoStartup()).thenReturn(false);
        when(shadow.isRunning()).thenReturn(false);
        when(shadowProvider.getIfAvailable()).thenReturn(shadow);
        return new StartupWarmup(artifactService, registry, shadowProvider,
                provider(rubricValidator), provider(fhirPath), provider(pool), bridge, shadowEnabled, parallel);
    }

    private StartupWarmup warmup() {
        return warmup(false, false, false, null);
    }

    @Test
    void warmsBeforeStartingHeldBackListeners() throws Exception {
        warmup().warmThenStartListeners();

        var order = inOrder(artifactService, heldBack);
        order.verify(artifactService).warmValidationSupport();
        order.verify(heldBack).start();
        verify(shadow).start();
        verify(alreadyRunning, never()).start();
    }

    @Test
    void leavesTheDeadLetterContainerStopped() {
        warmup().warmThenStartListeners();

        verify(heldBack).start();
        verify(deadLetter, never()).start();
    }

    @Test
    void recognisesDeadLetterContainersByTheirIdSuffix() {
        MessageListenerContainer retry =
                container(false, false, "org.springframework.kafka.KafkaListenerEndpointContainer#0-Retry");
        MessageListenerContainer unnamed = container(false, false);

        org.junit.jupiter.api.Assertions.assertTrue(StartupWarmup.isDeadLetterContainer(deadLetter));
        org.junit.jupiter.api.Assertions.assertFalse(StartupWarmup.isDeadLetterContainer(retry));
        org.junit.jupiter.api.Assertions.assertFalse(StartupWarmup.isDeadLetterContainer(heldBack));
        org.junit.jupiter.api.Assertions.assertFalse(StartupWarmup.isDeadLetterContainer(unnamed));
    }

    @Test
    void startsListenersEvenWhenWarmupFails() throws Exception {
        when(rubricValidator.validateWithResult(any(IBaseResource.class))).thenThrow(new RuntimeException("boom"));

        warmup(true, false, false, null).warmThenStartListeners();

        verify(heldBack).start();
        verify(shadow).start();
    }

    @Test
    void artifactLoadFailureFailsStartupAsItDidBeforeAndStartsNoListeners() throws Exception {
        doThrow(new java.io.IOException("db down")).when(artifactService).warmValidationSupport();
        StartupWarmup warmup = warmup();

        org.junit.jupiter.api.Assertions.assertThrows(StartupWarmup.ArtifactLoadFailed.class,
                warmup::warmThenStartListeners);

        verify(heldBack, never()).start();
        verify(shadow, never()).start();
    }

    @Test
    void listenersWaitForTheArtifactsHoweverLongTheyTake() throws Exception {
        CountDownLatch loading = new CountDownLatch(1);
        CountDownLatch loaded = new CountDownLatch(1);
        doAnswer(invocation -> {
            loading.countDown();
            loaded.await(30, TimeUnit.SECONDS);
            return null;
        }).when(artifactService).warmValidationSupport();
        StartupWarmup warmup = warmup();
        // no time at all for the rest of the warm-up: the limit must not reach the artifacts
        CompletableFuture<Void> startup = CompletableFuture.runAsync(() -> warmup.warmThenStartListeners(0));
        try {
            assertTrue(loading.await(10, TimeUnit.SECONDS));
            assertThrows(TimeoutException.class, () -> startup.get(300, TimeUnit.MILLISECONDS));
            verify(heldBack, never()).start();
            verify(shadow, never()).start();
        } finally {
            loaded.countDown();
        }
        startup.get(10, TimeUnit.SECONDS);
        verify(heldBack).start();
        verify(shadow).start();
    }

    @Test
    void listenersStartWhenTheRestOfTheWarmupTakesTooLong() throws Exception {
        CountDownLatch release = new CountDownLatch(1);
        when(rubricValidator.validateWithResult(any(IBaseResource.class))).thenAnswer(invocation -> {
            release.await(30, TimeUnit.SECONDS);
            return null;
        });
        try {
            warmup(true, false, false, null).warmThenStartListeners(1);

            verify(artifactService).warmValidationSupport();
            verify(heldBack).start();
            verify(shadow).start();
        } finally {
            release.countDown();
        }
    }

    @Test
    void rubricEngineIsNotWarmedWhenNeitherBridgeNorShadowIsEnabled() {
        warmup(false, false, true, null).warmThenStartListeners();

        verifyNoInteractions(rubricValidator);
        verifyNoInteractions(fhirPath);
        verify(heldBack).start();
    }

    @Test
    void rubricValidatorIsWarmedWhenShadowIsEnabled() {
        warmup(false, true, false, null).warmThenStartListeners();

        verify(rubricValidator).validateWithResult(any(IBaseResource.class));
        verify(heldBack).start();
    }

    @Test
    void rubricValidatorIsWarmedWhenBridgeIsEnabled() {
        warmup(true, false, false, null).warmThenStartListeners();

        verify(rubricValidator).validateWithResult(any(IBaseResource.class));
    }

    @Test
    void aFailingRubricValidatorStillStartsListeners() {
        when(rubricValidator.validateWithResult(any(IBaseResource.class))).thenThrow(new RuntimeException("boom"));

        warmup(true, false, false, null).warmThenStartListeners();

        verify(heldBack).start();
        verify(shadow).start();
    }

    @Test
    void everyCoreCheckThreadEvaluatesFhirPathOnce() {
        ThreadPoolTaskExecutor pool = new ThreadPoolTaskExecutor();
        pool.setCorePoolSize(3);
        pool.setMaxPoolSize(6);
        pool.setQueueCapacity(0);
        pool.setThreadNamePrefix("check-exec-");
        pool.initialize();
        Set<String> threads = ConcurrentHashMap.newKeySet();
        when(fhirPath.evaluateFirst(any(), anyString(), any())).thenAnswer(invocation -> {
            threads.add(Thread.currentThread().getName());
            return java.util.Optional.empty();
        });
        try {
            warmup(false, true, true, pool).warmThenStartListeners();

            verify(fhirPath, times(3)).evaluateFirst(any(), eq("name.family"), eq(StringType.class));
            assertEquals(3, threads.size(), "one evaluation on each of the three pool threads: " + threads);
            verify(heldBack).start();
        } finally {
            pool.shutdown();
        }
    }

    @Test
    void checkThreadsAreNotWarmedWhenChecksAreNotParallel() {
        ThreadPoolTaskExecutor pool = mock(ThreadPoolTaskExecutor.class);

        warmup(false, true, false, pool).warmThenStartListeners();

        verifyNoInteractions(pool);
        verifyNoInteractions(fhirPath);
    }
}
