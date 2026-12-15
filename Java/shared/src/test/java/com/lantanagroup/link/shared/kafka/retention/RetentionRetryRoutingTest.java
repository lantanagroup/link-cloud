package com.lantanagroup.link.shared.kafka.retention;

import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.common.header.Header;
import org.apache.kafka.common.header.internals.RecordHeaders;
import org.apache.kafka.common.record.TimestampType;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;

import java.util.List;
import java.util.Optional;
import java.util.stream.StreamSupport;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.mockito.ArgumentMatchers.same;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.verify;

class RetentionRetryRoutingTest {
    private static final String SERVICE = "MeasureEval";
    private static final String OTHER_SERVICE = "Validation";

    private final ConsumerRecordRecoverer delegate = mock(ConsumerRecordRecoverer.class);
    private final Exception failure = new IllegalStateException("database down");

    @Test
    void request_isAddressedToTheParticipantAlone_andNothingElseChanges() {
        RetentionCheckRequested request = request(null);
        ConsumerRecord<String, Object> record = record(Topics.RETENTION_CHECK_REQUESTED, request);
        record.headers().add("traceparent", Headers.getBytes("trace-1"));

        ConsumerRecord<?, ?> passedOn = recover(record);

        RetentionCheckRequested narrowed = (RetentionCheckRequested) passedOn.value();
        assertEquals(List.of(SERVICE), narrowed.getParticipants());
        assertEquals(request, narrowed.toBuilder().participants(null).build(), "only the participants change");
        assertEquals(List.of(SERVICE), exceptionServices(passedOn));
        assertEquals("trace-1", Headers.getString(passedOn.headers().lastHeader("traceparent").value()));
        assertEquals(record.topic(), passedOn.topic());
        assertEquals(record.partition(), passedOn.partition());
        assertEquals(record.offset(), passedOn.offset());
        assertEquals(record.timestamp(), passedOn.timestamp());
        assertEquals(record.key(), passedOn.key());

        assertNull(request.getParticipants(), "the consumed request is not touched");
        assertEquals(List.of(), exceptionServices(record), "nor are the consumed record's headers");
    }

    @Test
    void existingParticipantsAndServiceHeaders_areReplaced() {
        ConsumerRecord<String, Object> record =
                record(Topics.RETENTION_CHECK_REQUESTED_RETRY, request(List.of(SERVICE, OTHER_SERVICE)));
        record.headers().add(Headers.EXCEPTION_SERVICE, Headers.getBytes(OTHER_SERVICE));
        record.headers().add(Headers.EXCEPTION_SERVICE, Headers.getBytes("Report"));

        ConsumerRecord<?, ?> passedOn = recover(record);

        assertEquals(List.of(SERVICE), ((RetentionCheckRequested) passedOn.value()).getParticipants());
        assertEquals(List.of(SERVICE), exceptionServices(passedOn));
    }

    @Test
    void recordThatIsNotARequest_passesThroughUnchanged() {
        ConsumerRecord<String, Object> unreadable = record(Topics.RETENTION_CHECK_REQUESTED, null);

        assertSame(unreadable, recover(unreadable));
        assertEquals(List.of(), exceptionServices(unreadable));
    }

    @Test
    void retryNamingAnotherService_isForeign() {
        assertTrue(isForeign(Topics.RETENTION_CHECK_REQUESTED_RETRY, OTHER_SERVICE));
    }

    @Test
    void retryNamingThisService_isNotForeign_whateverTheCase() {
        assertFalse(isForeign(Topics.RETENTION_CHECK_REQUESTED_RETRY, SERVICE));
        assertFalse(isForeign(Topics.RETENTION_CHECK_REQUESTED_RETRY, "measureeval"));
    }

    @Test
    void retryNamingNoService_isNotForeign() {
        assertFalse(isForeign(Topics.RETENTION_CHECK_REQUESTED_RETRY, null));
    }

    @Test
    void requestNotFromTheRetryTopic_isNotForeign() {
        // .NET's RetryListener puts a retry back on the request topic with its header still on it.
        assertFalse(isForeign(Topics.RETENTION_CHECK_REQUESTED, OTHER_SERVICE));
    }

    private ConsumerRecord<?, ?> recover(ConsumerRecord<String, Object> record) {
        RetentionRetryRouting.forParticipant(SERVICE, delegate).accept(record, failure);
        ArgumentCaptor<ConsumerRecord<?, ?>> passedOn = ArgumentCaptor.captor();
        verify(delegate).accept(passedOn.capture(), same(failure));
        return passedOn.getValue();
    }

    private static boolean isForeign(String topic, String exceptionService) {
        ConsumerRecord<String, Object> record = record(topic, request(null));
        if (exceptionService != null) {
            record.headers().add(Headers.EXCEPTION_SERVICE, Headers.getBytes(exceptionService));
        }
        return RetentionRetryRouting.isForeignRetry(record, SERVICE);
    }

    private static List<String> exceptionServices(ConsumerRecord<?, ?> record) {
        return StreamSupport.stream(record.headers().headers(Headers.EXCEPTION_SERVICE).spliterator(), false)
                .map(Header::value)
                .map(Headers::getString)
                .toList();
    }

    private static RetentionCheckRequested request(List<String> participants) {
        return RetentionCheckRequested.builder()
                .retentionCleanupId("6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34")
                .mode(RetentionMode.SCRUB)
                .reports(List.of(
                        RetentionReport.builder().facilityId("Hospital1").reportScheduleId("report-1").build(),
                        RetentionReport.builder().facilityId("Hospital1").reportScheduleId("report-2").build()))
                .participants(participants)
                .build();
    }

    private static ConsumerRecord<String, Object> record(String topic, Object value) {
        return new ConsumerRecord<>(topic, 2, 41L, 1_700_000_000_000L, TimestampType.CREATE_TIME, 36, 100,
                "6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34", value, new RecordHeaders(), Optional.of(3));
    }
}
