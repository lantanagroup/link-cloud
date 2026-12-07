package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.FindingDto;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.CanonicalType;
import org.hl7.fhir.r4.model.CodeType;
import org.hl7.fhir.r4.model.CodeableConcept;
import org.hl7.fhir.r4.model.Extension;
import org.hl7.fhir.r4.model.IntegerType;
import org.hl7.fhir.r4.model.MeasureReport;
import org.hl7.fhir.r4.model.OperationOutcome;
import org.hl7.fhir.r4.model.Reference;
import org.hl7.fhir.r4.model.Resource;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.stereotype.Component;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.UUID;

/**
 * Builds the single pre-qualification {@link OperationOutcome} written to the patient NDJSON. For the legacy
 * validator, {@link #build} writes one issue per <em>submitted</em> category (a category with {@code submit=true})
 * and source profile that has at least one finding. See LEGLINK-425 and LEGLINK-1172. For the rubric engine,
 * {@link #buildFromRubric} writes one issue per failed rubric check instead.
 */
@Component
public class PreQualOperationOutcomeBuilder {
    private final Logger _logger = LoggerFactory.getLogger(PreQualOperationOutcomeBuilder.class);

    static final String PQ_ISSUE_CAT_URL = "http://hl7.org/fhir/us/core/StructureDefinition/pq-issue-cat";
    static final String PQ_ISSUE_PROFILE_URL = "http://nhsnlink.org/pq-issue-profile";
    static final String OO_TOTAL_URL = "http://nhsnlink.org/oo-total";
    /** R4 OperationOutcome declares only {@code issue}, so an extension is the only place for the patient. */
    static final String PQ_QUALIFYING_PATIENT_URL = "http://nhsnlink.org/pq-qualifying-patient";
    /** Entry position and id, the shape every expression here takes. {@link InstanceAnchoredExpression}. */
    static final String MEASURE_REPORT_LOCATOR =
            "Bundle.entry[%d].resource.ofType(MeasureReport).where(id = '%s').extension[0]";

    public record MeasureReportRef(int index, String id) {
    }

    /** What an issue takes from one rubric check: its declared severity and its {@code failureMessage}. */
    public record RubricCheckInfo(Severity severity, String failureMessage) {
    }

    private record IssueKey(String categoryId, String profile) {
    }

    /**
     * @return empty when no finding maps to a submitted category. {@code measureReport} and
     * {@code patientId} may be null.
     */
    public Optional<OperationOutcome> build(
            List<Result> results, MeasureReportRef measureReport, String patientId,
            boolean writeExpressions) {
        // Keyed by category id, not the Category entity: Category defines no equals/hashCode, so two
        // instances of one logical category would group separately and duplicate its issue, inflating
        // oo-total. LinkedHashMap keeps issue order deterministic.
        Map<IssueKey, List<Result>> byIssueKey = new LinkedHashMap<>();
        for (Result result : results) {
            List<Category> categories = result.getCategories();
            if (categories == null) {
                continue;
            }
            for (Category category : categories) {
                if (category.isSubmit()) {
                    byIssueKey.computeIfAbsent(new IssueKey(category.getId(), result.getProfile()), key -> new ArrayList<>())
                            .add(result);
                }
            }
        }

        if (byIssueKey.isEmpty()) {
            return Optional.empty();
        }

        OperationOutcome operationOutcome = new OperationOutcome();
        operationOutcome.setId(UUID.randomUUID().toString());

        for (Map.Entry<IssueKey, List<Result>> entry : byIssueKey.entrySet()) {
            IssueKey key = entry.getKey();
            List<Result> categoryResults = entry.getValue();

            OperationOutcome.OperationOutcomeIssueComponent issue = operationOutcome.addIssue()
                    .setSeverity(OperationOutcome.IssueSeverity.ERROR)
                    .setCode(OperationOutcome.IssueType.PROCESSING)
                    .setDetails(new CodeableConcept().setText(categoryResults.get(0).getMessage()));

            issue.addExtension(new Extension(PQ_ISSUE_CAT_URL, new CodeType(key.categoryId())));
            if (key.profile() != null) {
                issue.addExtension(new Extension(PQ_ISSUE_PROFILE_URL, new CanonicalType(key.profile())));
            }
            if (writeExpressions) {
                addMeasureReportLocator(issue, measureReport);
                categoryResults.forEach(r -> issue.addExpression(r.getExpression()));
            }
        }

        return Optional.of(finish(operationOutcome, patientId));
    }

    /**
     * Builds the same OperationOutcome from rubric engine findings, with the rubric's checks in place of legacy
     * categories: one issue per check that has an ERROR or WARNING finding, its {@code pq-issue-cat} being the
     * check's id and its {@code details.text} the check's {@code failureMessage}. INFORMATION findings, which
     * include those a check could not evaluate, are left out. Each finding becomes one expression, a locator for
     * the resource it names; a finding naming no resource in the bundle has none.
     *
     * @param checks the rubric's checks by id; a finding whose check is missing still gets an issue, without
     *               {@code details}
     * @return empty when no finding qualifies. {@code measureReport} and {@code patientId} may be null.
     */
    public Optional<OperationOutcome> buildFromRubric(
            List<FindingDto> findings, Map<String, RubricCheckInfo> checks, Bundle bundle,
            MeasureReportRef measureReport, String patientId, boolean writeExpressions) {
        Map<String, List<FindingDto>> byCheck = new LinkedHashMap<>();
        for (FindingDto finding : findings == null ? List.<FindingDto>of() : findings) {
            Severity severity = emittedSeverity(finding);
            if (finding.getCheckId() == null || (severity != Severity.ERROR && severity != Severity.WARNING)) {
                continue;
            }
            byCheck.computeIfAbsent(finding.getCheckId(), id -> new ArrayList<>()).add(finding);
        }

        if (byCheck.isEmpty()) {
            return Optional.empty();
        }

        Map<String, String> locators = writeExpressions
                ? InstanceAnchoredExpression.locatorsByReference(bundle)
                : Map.of();
        int unlocated = 0;

        OperationOutcome operationOutcome = new OperationOutcome();
        operationOutcome.setId(UUID.randomUUID().toString());

        for (Map.Entry<String, List<FindingDto>> entry : byCheck.entrySet()) {
            List<FindingDto> checkFindings = entry.getValue();
            RubricCheckInfo check = checks == null ? null : checks.get(entry.getKey());

            OperationOutcome.OperationOutcomeIssueComponent issue = operationOutcome.addIssue()
                    .setSeverity(toIssueSeverity(issueSeverity(check, checkFindings)))
                    .setCode(OperationOutcome.IssueType.PROCESSING);
            if (check != null && check.failureMessage() != null && !check.failureMessage().isBlank()) {
                issue.setDetails(new CodeableConcept().setText(check.failureMessage()));
            }
            issue.addExtension(new Extension(PQ_ISSUE_CAT_URL, new CodeType(entry.getKey())));

            if (!writeExpressions) {
                continue;
            }
            addMeasureReportLocator(issue, measureReport);
            for (FindingDto finding : checkFindings) {
                String locator = finding.getLocation() == null ? null : locators.get(finding.getLocation());
                if (locator == null) {
                    unlocated++;
                    continue;
                }
                issue.addExpression(locator);
            }
        }

        if (unlocated > 0) {
            _logger.debug("{} rubric finding(s) name no resource with an id in the bundle; "
                    + "their expressions are omitted", unlocated);
        }
        return Optional.of(finish(operationOutcome, patientId));
    }

    private void addMeasureReportLocator(
            OperationOutcome.OperationOutcomeIssueComponent issue, MeasureReportRef measureReport) {
        // The id is checked as well as the ref: a null id formats to where(id = 'null'), valid
        // FHIRPath that silently selects nothing. Omitting the locator is the honest outcome.
        if (measureReport == null || measureReport.id() == null) {
            _logger.warn("No identifiable MeasureReport in the bundle; omitting the MeasureReport locator expression");
            return;
        }
        issue.addExpression(String.format(MEASURE_REPORT_LOCATOR, measureReport.index(), measureReport.id()));
    }

    private OperationOutcome finish(OperationOutcome operationOutcome, String patientId) {
        if (patientId != null) {
            operationOutcome.addExtension(
                    new Extension(PQ_QUALIFYING_PATIENT_URL, new Reference("Patient/" + patientId)));
        } else {
            _logger.warn("No patient id available; omitting the pq-qualifying-patient extension");
        }
        operationOutcome.addExtension(new Extension(OO_TOTAL_URL, new IntegerType(operationOutcome.getIssue().size())));
        return operationOutcome;
    }

    /** What the check emitted, before any category override moved it. */
    private static Severity emittedSeverity(FindingDto finding) {
        return finding.getOriginalSeverity() != null ? finding.getOriginalSeverity() : finding.getSeverity();
    }

    /** The check's own severity when it declares one, otherwise the worst its findings carry. */
    private static Severity issueSeverity(RubricCheckInfo check, List<FindingDto> findings) {
        if (check != null && check.severity() != null) {
            return check.severity();
        }
        boolean anyError = findings.stream().anyMatch(f -> emittedSeverity(f) == Severity.ERROR);
        return anyError ? Severity.ERROR : Severity.WARNING;
    }

    private static OperationOutcome.IssueSeverity toIssueSeverity(Severity severity) {
        return switch (severity) {
            case ERROR -> OperationOutcome.IssueSeverity.ERROR;
            case WARNING -> OperationOutcome.IssueSeverity.WARNING;
            case INFORMATION -> OperationOutcome.IssueSeverity.INFORMATION;
        };
    }

    /** The first MeasureReport's entry position and id, or null when the bundle holds none. */
    public MeasureReportRef resolveMeasureReport(Bundle bundle) {
        if (bundle == null) {
            return null;
        }
        List<Bundle.BundleEntryComponent> entries = bundle.getEntry();
        for (int index = 0; index < entries.size(); index++) {
            Resource resource = entries.get(index).getResource();
            if (resource instanceof MeasureReport) {
                return new MeasureReportRef(index, resource.getIdElement().getIdPart());
            }
        }
        return null;
    }
}
