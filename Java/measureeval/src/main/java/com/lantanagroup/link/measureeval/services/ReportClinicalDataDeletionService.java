package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.configs.RetentionSettings;
import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.entities.Resource;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.retention.ReportDataDeletionException;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.mongodb.MongoInterruptedException;
import com.mongodb.client.MongoCollection;
import com.mongodb.client.model.FindOneAndUpdateOptions;
import com.mongodb.client.model.ReturnDocument;
import org.bson.Document;
import org.bson.conversions.Bson;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.data.mongodb.core.MongoOperations;
import org.springframework.stereotype.Service;
import org.springframework.util.Assert;
import org.springframework.util.StringUtils;

import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.concurrent.CancellationException;
import java.util.function.Function;

import static com.mongodb.client.model.Filters.and;
import static com.mongodb.client.model.Filters.elemMatch;
import static com.mongodb.client.model.Filters.eq;
import static com.mongodb.client.model.Filters.gt;
import static com.mongodb.client.model.Filters.in;
import static com.mongodb.client.model.Filters.ne;
import static com.mongodb.client.model.Projections.include;
import static com.mongodb.client.model.Sorts.ascending;
import static com.mongodb.client.model.Updates.pull;
import static com.mongodb.client.model.Updates.set;

/**
 * Deletes the FHIR resources MeasureEval stores for one report, for data retention (LEGLINK-1214). See
 * dev-docs/retention-measureeval.md.
 *
 * <p>A stored resource carries a facility and a correlation but no report. The report's
 * {@link PatientReportingEvaluationStatus} documents, one per correlation, say which correlations are its own.
 *
 * <p>A correlation can belong to several reports, because one discharge feeds every report period open at the time.
 * So its resources are deleted only when every report on its status document has had its clinical data removed, which
 * is recorded on the document. Until then the report being cleaned up is done, and the last one to age out takes
 * the resources with it.
 *
 * <p>A scrub keeps the status documents. A purge takes the report off them, and deletes a document that lists no
 * other report.
 *
 * <p>Each database call is small and bounded, to suit Cosmos DB for MongoDB RU, and is repeated after a wait when it
 * is throttled. A failure keeps what was already deleted. Running it again removes the rest; a report with nothing
 * left deletes 0.
 *
 * <p>The driver is used directly, rather than through queries on the entities, so that ids go back to the database
 * exactly as they came and a batch can never match nothing and repeat forever.
 */
@Service
public class ReportClinicalDataDeletionService {
    private static final Logger logger = LoggerFactory.getLogger(ReportClinicalDataDeletionService.class);

    private static final String ID = "_id";
    private static final String FACILITY_ID = "facilityId";
    private static final String CORRELATION_ID = "correlationId";
    private static final String REPORTS = "reports";
    private static final String REPORT_TRACKING_ID = "reportTrackingId";
    private static final String REMOVED_DATE = "clinicalDataRemovedDate";
    private static final String REPORTS_TRACKING_ID = REPORTS + "." + REPORT_TRACKING_ID;

    private final MongoOperations mongoOperations;
    private final CosmosThrottle throttle;
    private final RetentionSettings settings;

    public ReportClinicalDataDeletionService(
            MongoOperations mongoOperations, CosmosThrottle throttle, RetentionSettings settings) {
        this.mongoOperations = mongoOperations;
        this.throttle = throttle;
        this.settings = settings;
    }

    /**
     * Deletes the report's stored resources that no other report still needs, and on {@link RetentionMode#PURGE}
     * takes the report off its status documents.
     *
     * @return the resources deleted, plus the status documents deleted on a purge
     * @throws ReportDataDeletionException when a call fails; it carries the number deleted before that
     * @throws CancellationException       when the thread is interrupted, as on shutdown
     */
    public long deleteReportData(String facilityId, String reportId, RetentionMode mode) {
        Assert.hasText(facilityId, "facilityId is required");
        Assert.hasText(reportId, "reportId is required");
        Assert.notNull(mode, "mode is required");

        Deletion deletion = new Deletion(facilityId, reportId, mode);
        try {
            deletion.run();
        } catch (CancellationException e) {
            // Shutdown, not a failure of this report: the caller must not report it as one.
            throw e;
        } catch (RuntimeException e) {
            if (isInterruption(e)) {
                Thread.currentThread().interrupt();
                throw cancelled();
            }
            throw new ReportDataDeletionException(deletion.deleted, e);
        }
        logger.info("Deleted {} MeasureEval documents mode={} facility={} report={}; {} of its {} correlations are"
                        + " still needed by other reports",
                deletion.deleted,
                mode,
                LogUtils.sanitize(facilityId),
                LogUtils.sanitize(reportId),
                deletion.stillNeeded,
                deletion.correlations);
        return deletion.deleted;
    }

    /** One report's deletion, with its running totals. */
    private class Deletion {
        private final String facilityId;
        private final String reportId;
        private final RetentionMode mode;
        private long deleted;
        private long correlations;
        private long stillNeeded;

        Deletion(String facilityId, String reportId, RetentionMode mode) {
            this.facilityId = facilityId;
            this.reportId = reportId;
            this.mode = mode;
        }

        void run() {
            // Pages continue from the last id read, because skip costs more the further it goes. Every id here is an
            // ObjectId, generated on insert, so they compare with each other.
            Object lastId = null;
            List<Document> page;
            do {
                page = nextPage(lastId);
                for (Document status : page) {
                    lastId = status.get(ID);
                    deleteCorrelation(lastId);
                }
            } while (page.size() == settings.correlationPageSize());
        }

        private List<Document> nextPage(Object lastId) {
            Bson ofReport = and(eq(REPORTS_TRACKING_ID, reportId), eq(FACILITY_ID, facilityId));
            return statuses(collection -> collection
                    .find(lastId == null ? ofReport : and(ofReport, gt(ID, lastId)))
                    .projection(include(ID))
                    .sort(ascending(ID))
                    .limit(settings.correlationPageSize())
                    .into(new ArrayList<>()));
        }

        /** The order matters: whatever it is interrupted after, running it again finishes the job. */
        private void deleteCorrelation(Object statusId) {
            Document status = markRemoved(statusId);
            if (status == null) {
                return; // Purged by another instance since the page was read.
            }
            correlations++;
            List<Document> reports = status.getList(REPORTS, Document.class);
            if (reports.stream().allMatch(report -> report.get(REMOVED_DATE) != null)) {
                deleteResources(status.getString(CORRELATION_ID));
            } else {
                stillNeeded++;
                logger.debug("Keeping the resources of status document {}: another report still needs them", statusId);
            }
            if (mode == RetentionMode.PURGE) {
                purge(statusId, reports);
            }
        }

        /**
         * Records that the report's data is removed and returns the document as it is after that. Update and read are
         * one step, so when two reports sharing a correlation are cleaned up at once, the second sees both dates.
         */
        private Document markRemoved(Object statusId) {
            Date now = new Date();
            return statuses(collection -> collection.findOneAndUpdate(
                    eq(ID, statusId),
                    set(REPORTS + ".$[report]." + REMOVED_DATE, now),
                    new FindOneAndUpdateOptions()
                            // A date already there is when the data really went, so it stays.
                            .arrayFilters(List.of(and(
                                    eq("report." + REPORT_TRACKING_ID, reportId),
                                    eq("report." + REMOVED_DATE, null))))
                            .projection(include(CORRELATION_ID, REPORTS_TRACKING_ID, REPORTS + "." + REMOVED_DATE))
                            .returnDocument(ReturnDocument.AFTER)));
        }

        private void deleteResources(String correlationId) {
            if (!StringUtils.hasText(correlationId)) {
                // Matching on no correlation would match resources of every correlation that lacks one.
                logger.warn("A status document of report {} has no correlation id, so no resources can be found for it",
                        LogUtils.sanitize(reportId));
                return;
            }
            Bson ofCorrelation = and(eq(FACILITY_ID, facilityId), eq(CORRELATION_ID, correlationId));
            while (true) {
                List<Object> ids = resources(collection -> collection
                        .find(ofCorrelation)
                        .projection(include(ID))
                        .limit(settings.deleteBatchSize())
                        .map(resource -> resource.get(ID))
                        .into(new ArrayList<>()));
                if (ids.isEmpty()) {
                    return;
                }
                deleted += resources(collection -> collection.deleteMany(in(ID, ids)).getDeletedCount());
            }
        }

        private void purge(Object statusId, List<Document> reports) {
            boolean hasOthers = reports.stream().anyMatch(report -> !reportId.equals(report.get(REPORT_TRACKING_ID)));
            if (hasOthers) {
                // Another instance may have purged the others since the document was read, so the update checks again.
                // Without that it could leave a document that lists no report, which no later run would find.
                hasOthers = null != statuses(collection -> collection.findOneAndUpdate(
                        and(eq(ID, statusId), elemMatch(REPORTS, ne(REPORT_TRACKING_ID, reportId))),
                        pull(REPORTS, new Document(REPORT_TRACKING_ID, reportId)),
                        new FindOneAndUpdateOptions().projection(include(ID))));
            }
            if (!hasOthers) {
                // Deleted while it still lists the report, so that a run stopped before this finds it again.
                deleted += statuses(collection -> collection.deleteOne(eq(ID, statusId)).getDeletedCount());
            }
        }

        private <T> T statuses(Function<MongoCollection<Document>, T> call) {
            return call(PatientReportingEvaluationStatus.class, call);
        }

        private <T> T resources(Function<MongoCollection<Document>, T> call) {
            return call(Resource.class, call);
        }

        private <T> T call(Class<?> entity, Function<MongoCollection<Document>, T> call) {
            // A delete of a large report can outlast shutdown's grace period; stop between calls.
            if (Thread.currentThread().isInterrupted()) {
                throw cancelled();
            }
            return throttle.run(() -> mongoOperations.execute(entity, call::apply));
        }
    }

    private static CancellationException cancelled() {
        return new CancellationException("Interrupted while deleting a report's clinical data");
    }

    private static boolean isInterruption(Throwable failure) {
        for (Throwable cause = failure; cause != null; cause = cause.getCause()) {
            if (cause instanceof MongoInterruptedException) {
                return true;
            }
        }
        return false;
    }
}
