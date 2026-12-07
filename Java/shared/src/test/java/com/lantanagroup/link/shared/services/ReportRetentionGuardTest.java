package com.lantanagroup.link.shared.services;

import com.lantanagroup.link.shared.entities.ReportScheduleModel;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.NullSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.http.HttpStatus;
import org.springframework.web.client.HttpClientErrorException;
import org.springframework.web.client.HttpServerErrorException;
import org.springframework.web.client.ResourceAccessException;
import org.springframework.web.server.ResponseStatusException;

import static org.junit.jupiter.api.Assertions.*;
import static org.mockito.Mockito.*;

/**
 * A report's clinical data stops being served once Report says the report is pending deletion or scrubbed
 * (LEGLINK-1216), and is not served on a guess when Report cannot be asked.
 */
class ReportRetentionGuardTest {
    private static final String REPORT_ID = "37a93980-ffc4-431c-84c6-b87ac14762d8";

    private final ReportClient reportClient = mock(ReportClient.class);
    private final ReportRetentionGuard guard = new ReportRetentionGuard(reportClient);

    @ParameterizedTest
    @CsvSource({
            "Scrubbed,The report's clinical data has been removed. It can no longer be downloaded.",
            "scrubbed,The report's clinical data has been removed. It can no longer be downloaded.",
            "PendingDeletion,The report's clinical data is pending deletion. It can no longer be downloaded."})
    void refusesWith409AndTheReason(String retentionStatus, String expectedReason) {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenReturn(schedule(retentionStatus));

        var refused = assertThrows(ResponseStatusException.class, () -> guard.requireClinicalData(REPORT_ID));

        assertEquals(HttpStatus.CONFLICT, refused.getStatusCode());
        assertEquals(expectedReason, refused.getReason());
    }

    // A Report that predates the field sends no status, and cannot have started a cleanup.
    @ParameterizedTest
    @NullSource
    @ValueSource(strings = {"None", "", "SomethingNewer"})
    void allowsAReportThatHasNeverBeenInACleanup(String retentionStatus) {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenReturn(schedule(retentionStatus));

        assertDoesNotThrow(() -> guard.requireClinicalData(REPORT_ID));
    }

    // Soft-deleted reports are scrubbed too, and Report answers 404 for one unless it is asked for them.
    @Test
    void asksReportForSoftDeletedReportsToo() {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenReturn(schedule("None"));

        guard.requireClinicalData(REPORT_ID);

        verify(reportClient).getReportSchedule(REPORT_ID, true);
        verifyNoMoreInteractions(reportClient);
    }

    // Only Report starts a cleanup, so a report it has no record of has never been in one.
    @ParameterizedTest
    @ValueSource(ints = {404, 400})
    void allowsAReportThatReportDoesNotKnow(int status) {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenThrow(
                HttpClientErrorException.create(HttpStatus.valueOf(status), "", null, null, null));

        assertDoesNotThrow(() -> guard.requireClinicalData(REPORT_ID));
    }

    @Test
    void allowsAnEmptyAnswer() {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenReturn(null);

        assertDoesNotThrow(() -> guard.requireClinicalData(REPORT_ID));
    }

    @Test
    void refusesWith503WhenReportFails() {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenThrow(
                HttpServerErrorException.create(HttpStatus.INTERNAL_SERVER_ERROR, "", null, null, null));

        assertUnavailable();
    }

    @Test
    void refusesWith503WhenReportCannotBeReached() {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenThrow(new ResourceAccessException("Connection refused"));

        assertUnavailable();
    }

    @Test
    void refusesWith503WhenReportRejectsTheCall() {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenThrow(
                HttpClientErrorException.create(HttpStatus.UNAUTHORIZED, "", null, null, null));

        assertUnavailable();
    }

    // The route to Report is configuration, and a missing one must not open the downloads.
    @Test
    void refusesWith503WhenTheRouteToReportIsNotConfigured() {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenThrow(new IllegalStateException("No base URL"));

        assertUnavailable();
    }

    @Test
    void anAlreadyFetchedReportIsCheckedWithoutAskingAgain() {
        var refused = assertThrows(ResponseStatusException.class,
                () -> ReportRetentionGuard.requireClinicalData(schedule("Scrubbed")));

        assertEquals(HttpStatus.CONFLICT, refused.getStatusCode());
        assertDoesNotThrow(() -> ReportRetentionGuard.requireClinicalData(schedule("None")));
        assertDoesNotThrow(() -> ReportRetentionGuard.requireClinicalData((ReportScheduleModel) null));
    }

    private void assertUnavailable() {
        var refused = assertThrows(ResponseStatusException.class, () -> guard.requireClinicalData(REPORT_ID));

        assertEquals(HttpStatus.SERVICE_UNAVAILABLE, refused.getStatusCode());
        assertEquals(ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL, refused.getReason());
    }

    private static ReportScheduleModel schedule(String retentionStatus) {
        var schedule = new ReportScheduleModel();
        schedule.setId(REPORT_ID);
        schedule.setRetentionStatus(retentionStatus);
        return schedule;
    }
}
