package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.records.ShadowCompareEvent;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.ObjectProvider;
import org.springframework.kafka.config.KafkaListenerEndpointRegistry;
import org.springframework.kafka.listener.ConcurrentMessageListenerContainer;
import org.springframework.kafka.listener.MessageListenerContainer;

import java.util.List;

import static org.mockito.Mockito.*;

class StartupWarmupTest {
    private final ArtifactService artifactService = mock(ArtifactService.class);
    private final ValidationService validationService = mock(ValidationService.class);
    private final KafkaListenerEndpointRegistry registry = mock(KafkaListenerEndpointRegistry.class);
    @SuppressWarnings("unchecked")
    private final ObjectProvider<ConcurrentMessageListenerContainer<String, ShadowCompareEvent>> shadowProvider =
            mock(ObjectProvider.class);

    private final MessageListenerContainer heldBack = container(false, false);
    private final MessageListenerContainer alreadyRunning = container(true, true);
    @SuppressWarnings("unchecked")
    private final ConcurrentMessageListenerContainer<String, ShadowCompareEvent> shadow =
            mock(ConcurrentMessageListenerContainer.class);

    private static MessageListenerContainer container(boolean autoStartup, boolean running) {
        MessageListenerContainer container = mock(MessageListenerContainer.class);
        when(container.isAutoStartup()).thenReturn(autoStartup);
        when(container.isRunning()).thenReturn(running);
        return container;
    }

    private StartupWarmup warmup() {
        when(registry.getListenerContainers()).thenReturn(List.of(heldBack, alreadyRunning));
        when(shadow.isAutoStartup()).thenReturn(false);
        when(shadow.isRunning()).thenReturn(false);
        when(shadowProvider.getIfAvailable()).thenReturn(shadow);
        return new StartupWarmup(artifactService, validationService, registry, shadowProvider);
    }

    @Test
    void warmsBeforeStartingHeldBackListeners() throws Exception {
        warmup().warmThenStartListeners();

        var order = inOrder(artifactService, validationService, heldBack);
        order.verify(artifactService).warmValidationSupport();
        order.verify(validationService).warmUp();
        order.verify(heldBack).start();
        verify(shadow).start();
        verify(alreadyRunning, never()).start();
    }

    @Test
    void startsListenersEvenWhenWarmupFails() throws Exception {
        doThrow(new RuntimeException("boom")).when(validationService).warmUp();

        warmup().warmThenStartListeners();

        verify(heldBack).start();
        verify(shadow).start();
    }

    @Test
    void startsListenersEvenWhenArtifactLoadFails() throws Exception {
        doThrow(new java.io.IOException("db down")).when(artifactService).warmValidationSupport();

        warmup().warmThenStartListeners();

        verify(validationService, never()).warmUp();
        verify(heldBack).start();
        verify(shadow).start();
    }
}
