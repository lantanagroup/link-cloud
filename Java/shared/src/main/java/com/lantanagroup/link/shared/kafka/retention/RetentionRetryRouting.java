package com.lantanagroup.link.shared.kafka.retention;

import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.common.header.Header;
import org.apache.kafka.common.header.internals.RecordHeaders;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;

import java.util.List;

/**
 * Keeps one participant's retries away from the others. Every participant consumes {@code RetentionCheckRequested}
 * and they all share its {@code -Retry} topic, so without this a database outage in one service would make every
 * other service clean up the same reports again on each retry.
 *
 * <p>See "Retries" in dev-docs/retention-events.md; the .NET participants follow the same rule.
 */
public final class RetentionRetryRouting {
    private static final String RETRY_SUFFIX = "-Retry";

    private RetentionRetryRouting() {
    }

    /**
     * Addresses a failed request to one participant before the delegate republishes it: its {@code Participants}
     * becomes that service alone, and {@code X-Exception-Service} names it. The delegate gets a copy, so the
     * consumed record is left as it was. Any record that is not a readable retention request passes through as is.
     */
    public static ConsumerRecordRecoverer forParticipant(String serviceName, ConsumerRecordRecoverer delegate) {
        return (record, exception) -> delegate.accept(
                record.value() instanceof RetentionCheckRequested request
                        ? addressedTo(serviceName, record, request)
                        : record,
                exception);
    }

    /**
     * Whether the record is a retry some other service asked for. {@code Participants} already excludes the others
     * on a retry addressed by {@link #forParticipant}; the header also covers one from a participant that stamps it
     * but does not narrow the list. With no header the retry is not foreign, so that retries already on the topic
     * when this was deployed are still processed.
     */
    public static boolean isForeignRetry(ConsumerRecord<?, ?> record, String serviceName) {
        if (!record.topic().endsWith(RETRY_SUFFIX)) {
            return false;
        }
        Header service = record.headers().lastHeader(Headers.EXCEPTION_SERVICE);
        return service != null
                && service.value() != null
                && !Headers.getString(service.value()).equalsIgnoreCase(serviceName);
    }

    private static ConsumerRecord<?, ?> addressedTo(
            String serviceName, ConsumerRecord<?, ?> record, RetentionCheckRequested request) {
        RecordHeaders headers = new RecordHeaders(record.headers().toArray());
        // Replaced, not added to: .NET's RetryListener reads the last value, and others may read the first.
        headers.remove(Headers.EXCEPTION_SERVICE);
        headers.add(Headers.EXCEPTION_SERVICE, Headers.getBytes(serviceName));
        return new ConsumerRecord<>(
                record.topic(),
                record.partition(),
                record.offset(),
                record.timestamp(),
                record.timestampType(),
                record.serializedKeySize(),
                record.serializedValueSize(),
                record.key(),
                request.toBuilder().participants(List.of(serviceName)).build(),
                headers,
                record.leaderEpoch());
    }
}
