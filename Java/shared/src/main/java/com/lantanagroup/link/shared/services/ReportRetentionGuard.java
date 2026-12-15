package com.lantanagroup.link.shared.services;

import com.lantanagroup.link.shared.entities.ReportScheduleModel;
import com.lantanagroup.link.shared.utils.LogUtils;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.http.HttpStatus;
import org.springframework.web.client.HttpClientErrorException;
import org.springframework.web.server.ResponseStatusException;

/**
 * Refuses to serve a report's clinical data once the report is pending deletion or has been scrubbed
 * (LEGLINK-1216).
 *
 * <p>Only Report knows a report's retention status, so each check asks Report. A participant that has
 * already deleted its own rows cannot tell "scrubbed" from "never had any", and one that has not deleted
 * them yet must stop serving them as soon as the cleanup starts.
 */
public class ReportRetentionGuard {
    public static final String PENDING_DELETION = "PendingDeletion";
    public static final String SCRUBBED = "Scrubbed";

    public static final String PENDING_DELETION_DETAIL = "The report's clinical data is pending deletion.";
    public static final String SCRUBBED_DETAIL = "The report's clinical data has been removed.";
    public static final String DOWNLOAD_REFUSED = "It can no longer be downloaded.";
    public static final String STATUS_UNAVAILABLE_DETAIL =
            "The report's retention status could not be checked, so its clinical data cannot be served. Try again later.";

    private static final Logger logger = LoggerFactory.getLogger(ReportRetentionGuard.class);

    private final ReportClient reportClient;

    public ReportRetentionGuard(ReportClient reportClient) {
        this.reportClient = reportClient;
    }

    /**
     * Why the clinical data of a report with this retention status is unavailable, or null when it is
     * available. A missing or unknown status is available: a Report that predates the field does not send
     * it, and such a Report cannot have started a cleanup.
     */
    public static String unavailableDetail(String retentionStatus) {
        if (PENDING_DELETION.equalsIgnoreCase(retentionStatus)) {
            return PENDING_DELETION_DETAIL;
        }
        if (SCRUBBED.equalsIgnoreCase(retentionStatus)) {
            return SCRUBBED_DETAIL;
        }
        return null;
    }

    /**
     * Throws unless the report's clinical data may still be served.
     *
     * <ul>
     *   <li>409 when the report is pending deletion or scrubbed, with the reason.</li>
     *   <li>503 when Report cannot be asked. The data is not served on a guess.</li>
     *   <li>Nothing when Report does not know the report at all: only Report starts a cleanup, so a report
     *       it has no record of has never been in one. Soft-deleted reports are looked up too.</li>
     * </ul>
     */
    public void requireClinicalData(String reportId) {
        ReportScheduleModel schedule;
        try {
            schedule = fetchSchedule(reportId);
        } catch (HttpClientErrorException.NotFound | HttpClientErrorException.BadRequest e) {
            // Not a report Report has, or not an id it accepts: there is no cleanup to respect.
            return;
        }

        requireClinicalData(schedule);
    }

    /**
     * Gets the report for a caller that needs the schedule itself, and throws unless the report's clinical
     * data may still be served. The caller is spared a second call to Report.
     *
     * <p>The answers are those of {@link #requireClinicalData(String)}, soft-deleted reports included, with
     * one difference: a report Report does not have, or an id it does not accept, is rethrown as Report
     * answered it. The caller cannot go on without the schedule, so that error is its own to report.
     */
    public ReportScheduleModel getScheduleWithClinicalData(String reportId) {
        ReportScheduleModel schedule = fetchSchedule(reportId);
        requireClinicalData(schedule);
        return schedule;
    }

    /**
     * Asks Report for the report, soft-deleted or not. A 404 or 400 from Report is left to the caller; any
     * other failure to ask is a 503.
     */
    private ReportScheduleModel fetchSchedule(String reportId) {
        try {
            return reportClient.getReportSchedule(reportId, true);
        } catch (HttpClientErrorException.NotFound | HttpClientErrorException.BadRequest e) {
            throw e;
        } catch (RuntimeException e) {
            logger.error("Could not read the retention status of report {} from Report: {}",
                    LogUtils.sanitize(reportId), LogUtils.sanitize(e.getMessage()));
            throw new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, STATUS_UNAVAILABLE_DETAIL, e);
        }
    }

    /**
     * Throws 409 with the reason when the already-fetched report is pending deletion or scrubbed.
     */
    public static void requireClinicalData(ReportScheduleModel schedule) {
        String detail = schedule == null ? null : unavailableDetail(schedule.getRetentionStatus());
        if (detail != null) {
            throw new ResponseStatusException(HttpStatus.CONFLICT, detail + " " + DOWNLOAD_REFUSED);
        }
    }
}
