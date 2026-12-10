package com.lantanagroup.link.shared.kafka.retention;

import com.lantanagroup.link.shared.config.KafkaRetryConfig;
import com.lantanagroup.link.shared.kafka.RetryTopicRecovererFactory;
import com.lantanagroup.link.shared.kafka.Topics;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;

import java.util.Set;

/** Builds the recoverer every {@link AbstractRetentionParticipant} needs. */
public final class RetentionParticipantRecoverers {

    private RetentionParticipantRecoverers() {
    }

    /**
     * Routes a retention request that failed as a whole to {@code -Retry}, and to {@code -Error} once retries run
     * out or it can never succeed, addressed to this service alone (see {@link RetentionRetryRouting}).
     *
     * <p>Before the request goes to {@code -Error} the hook replies with every report Failed: Report must get one
     * completion for every request, and being dead-lettered never replaces it. The reply comes first so that a
     * request is never on {@code -Error} unanswered. If the reply cannot be sent, the request is not dead-lettered
     * and not acknowledged, and is redelivered. The hook runs only for failures thrown while processing. A request
     * that cannot be deserialized is dead-lettered on the container thread, by the service's default error handler,
     * and gets no reply.
     *
     * @param kafkaTemplate      template used to republish the request
     * @param retryConfig        the service's retry policy
     * @param nonRetryable       the service's exception types that can never succeed on a retry
     * @param completionProducer sends the all-Failed reply, and names the service the retry is addressed to
     */
    public static ConsumerRecordRecoverer create(
            KafkaTemplate<?, ?> kafkaTemplate,
            KafkaRetryConfig retryConfig,
            Set<Class<? extends Throwable>> nonRetryable,
            RetentionCompletionProducer completionProducer) {
        return RetentionRetryRouting.forParticipant(
                completionProducer.getServiceName(),
                RetryTopicRecovererFactory.create(
                        kafkaTemplate,
                        Topics.RETENTION_CHECK_REQUESTED_RETRY,
                        Topics.RETENTION_CHECK_REQUESTED_ERROR,
                        retryConfig,
                        nonRetryable,
                        completionProducer::sendAllFailed,
                        null));
    }
}
