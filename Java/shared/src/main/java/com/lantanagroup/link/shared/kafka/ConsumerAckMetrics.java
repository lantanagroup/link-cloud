package com.lantanagroup.link.shared.kafka;

import io.opentelemetry.api.OpenTelemetry;
import io.opentelemetry.api.common.AttributeKey;
import io.opentelemetry.api.common.Attributes;
import io.opentelemetry.api.metrics.LongCounter;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

/**
 * Counts acknowledgments the listener container refused, by topic. Never throws.
 *
 * <p>An occasional one is normal when a rebalance takes the partition away mid-record. A sustained rate means
 * offsets are not being committed and the topic's lag will not drain.</p>
 */
public final class ConsumerAckMetrics {
    public static final String ACK_REJECTED = "kafka_ack_rejected";

    private static final Logger logger = LoggerFactory.getLogger(ConsumerAckMetrics.class);
    private static final AttributeKey<String> TOPIC = AttributeKey.stringKey("topic");

    private final LongCounter ackRejected;

    public ConsumerAckMetrics(OpenTelemetry openTelemetry) {
        this.ackRejected = openTelemetry.getMeter(ConsumerAckMetrics.class.getName())
                .counterBuilder(ACK_REJECTED)
                .setDescription("Acknowledgments the Kafka listener container refused")
                .build();
    }

    public void ackRejected(String topic) {
        try {
            ackRejected.add(1L, Attributes.of(TOPIC, topic));
        } catch (RuntimeException e) {
            logger.debug("Could not record the {} counter", ACK_REJECTED, e);
        }
    }
}
