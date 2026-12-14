package com.lantanagroup.link.measureeval.configs;

import org.springframework.boot.context.properties.ConfigurationProperties;
import org.springframework.boot.context.properties.bind.DefaultValue;
import org.springframework.util.Assert;

import java.time.Duration;

/**
 * How data retention paces its work on Cosmos DB. The same settings serve every report; see
 * dev-docs/retention-measureeval.md. A value out of range stops the service from starting.
 *
 * @param deleteBatchSize     resources deleted by one database call
 * @param correlationPageSize status documents read by one database call
 * @param throttleMaxAttempts times a throttled database call is tried, the first included, before the whole request
 *                            is failed and retried through Kafka
 * @param throttleMaxBackoff  the longest wait before one of those tries
 */
@ConfigurationProperties("link.retention")
public record RetentionSettings(
        @DefaultValue("500") int deleteBatchSize,
        @DefaultValue("100") int correlationPageSize,
        @DefaultValue("10") int throttleMaxAttempts,
        @DefaultValue("PT30S") Duration throttleMaxBackoff) {

    private static final int MAX_BATCH = 5000;

    public RetentionSettings {
        Assert.isTrue(deleteBatchSize >= 1 && deleteBatchSize <= MAX_BATCH,
                "link.retention.delete-batch-size must be from 1 to " + MAX_BATCH);
        Assert.isTrue(correlationPageSize >= 1 && correlationPageSize <= MAX_BATCH,
                "link.retention.correlation-page-size must be from 1 to " + MAX_BATCH);
        Assert.isTrue(throttleMaxAttempts >= 1, "link.retention.throttle-max-attempts must be at least 1");
        Assert.isTrue(throttleMaxBackoff != null && throttleMaxBackoff.toMillis() >= 1,
                "link.retention.throttle-max-backoff must be at least a millisecond");
    }
}
