package com.lantanagroup.link.shared.kafka;

import io.opentelemetry.api.OpenTelemetry;
import io.opentelemetry.api.common.AttributeKey;
import io.opentelemetry.api.common.Attributes;
import io.opentelemetry.api.metrics.LongCounter;
import io.opentelemetry.api.metrics.LongCounterBuilder;
import io.opentelemetry.api.metrics.Meter;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.junit.jupiter.api.Test;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;

import java.util.List;
import java.util.concurrent.CopyOnWriteArrayList;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyLong;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.doThrow;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

class AbstractAsyncConsumerTest {
    private static final String TOPIC = "Topic-Retry";

    private final ConsumerRecordRecoverer recoverer = mock(ConsumerRecordRecoverer.class);
    private final LongCounter counter = mock(LongCounter.class);
    private final Acknowledgment ack = mock(Acknowledgment.class);

    private static final class TestConsumer extends AbstractAsyncConsumer<String, String> {
        private final List<String> processed = new CopyOnWriteArrayList<>();

        private TestConsumer(ConsumerRecordRecoverer recoverer) {
            super(recoverer);
        }

        @Override
        protected void process(ConsumerRecord<String, String> record) {
            processed.add(record.value());
            if (record.value().startsWith("bad")) {
                throw new IllegalStateException("processing failed");
            }
        }
    }

    private static ConsumerRecord<String, String> record(long offset, String value) {
        return new ConsumerRecord<>(TOPIC, 0, offset, "key", value);
    }

    private ConsumerAckMetrics metrics() {
        OpenTelemetry openTelemetry = mock(OpenTelemetry.class);
        Meter meter = mock(Meter.class);
        LongCounterBuilder builder = mock(LongCounterBuilder.class);
        when(openTelemetry.getMeter(anyString())).thenReturn(meter);
        when(meter.counterBuilder(ConsumerAckMetrics.ACK_REJECTED)).thenReturn(builder);
        when(builder.setDescription(anyString())).thenReturn(builder);
        when(builder.build()).thenReturn(counter);
        return new ConsumerAckMetrics(openTelemetry);
    }

    @Test
    void rejectedAck_isCounted_andTheNextRecordIsStillHandled() {
        TestConsumer consumer = new TestConsumer(recoverer);
        consumer.setAckMetrics(metrics());
        Acknowledgment rejected = mock(Acknowledgment.class);
        doThrow(new IllegalStateException("Unexpected ack")).when(rejected).acknowledge();

        consumer.doConsume(record(0, "first"), rejected);
        consumer.doConsume(record(1, "second"), ack);
        consumer.close();   // drains the executor

        assertEquals(List.of("first", "second"), consumer.processed);
        verify(counter).add(1L, Attributes.of(AttributeKey.stringKey("topic"), TOPIC));
        verify(ack).acknowledge();
        // The record was processed, so a refused ack must not send it to -Retry or -Error.
        verifyNoInteractions(recoverer);
    }

    @Test
    void rejectedAck_withoutMetrics_doesNotStopTheConsumer() {
        TestConsumer consumer = new TestConsumer(recoverer);
        Acknowledgment rejected = mock(Acknowledgment.class);
        doThrow(new IllegalStateException("Unexpected ack")).when(rejected).acknowledge();

        consumer.doConsume(record(0, "first"), rejected);
        consumer.doConsume(record(1, "second"), ack);
        consumer.close();

        verify(ack).acknowledge();
    }

    @Test
    void failedRecovery_isNotAcknowledged_norCountedAsARejectedAck() {
        TestConsumer consumer = new TestConsumer(recoverer);
        consumer.setAckMetrics(metrics());
        doThrow(new IllegalStateException("broker down")).when(recoverer).accept(any(), any());

        consumer.doConsume(record(0, "bad"), ack);
        consumer.close();

        verify(ack, never()).acknowledge();
        verify(counter, never()).add(anyLong(), any());
    }
}
