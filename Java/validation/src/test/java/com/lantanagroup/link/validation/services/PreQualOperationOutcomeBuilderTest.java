package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.FindingDto;
import com.lantanagroup.link.validation.models.RubricCheckInfo;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.CanonicalType;
import org.hl7.fhir.r4.model.CodeType;
import org.hl7.fhir.r4.model.DiagnosticReport;
import org.hl7.fhir.r4.model.Extension;
import org.hl7.fhir.r4.model.IntegerType;
import org.hl7.fhir.r4.model.MeasureReport;
import org.hl7.fhir.r4.model.OperationOutcome;
import org.hl7.fhir.r4.model.Reference;
import org.hl7.fhir.r4.model.StringType;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.Map;
import java.util.Optional;

import static org.junit.jupiter.api.Assertions.*;

class PreQualOperationOutcomeBuilderTest {

    private static final FhirContext FHIR_CONTEXT = FhirContext.forR4();
    private static final String MEASURE_REPORT_ID = "mr-1";
    private static final String PATIENT_ID = "patient-1";
    private static final PreQualOperationOutcomeBuilder.MeasureReportRef MEASURE_REPORT =
            new PreQualOperationOutcomeBuilder.MeasureReportRef(0, MEASURE_REPORT_ID);

    private PreQualOperationOutcomeBuilder builder;

    @BeforeEach
    void setUp() {
        builder = new PreQualOperationOutcomeBuilder();
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private Category category(String id, boolean acceptable) {
        return category(id, acceptable, true);
    }

    private Category category(String id, boolean acceptable, boolean submit) {
        Category category = new Category();
        category.setId(id);
        category.setAcceptable(acceptable);
        category.setSubmit(submit);
        return category;
    }

    private Result result(String message, String expression, Category... categories) {
        Result result = new Result();
        result.setMessage(message);
        result.setExpression(expression);
        result.setCategories(new ArrayList<>(Arrays.asList(categories)));
        return result;
    }

    private List<String> expressionStrings(OperationOutcome.OperationOutcomeIssueComponent issue) {
        return issue.getExpression().stream().map(StringType::getValue).toList();
    }

    // -------------------------------------------------------------------------
    // Grouping / issue content
    // -------------------------------------------------------------------------

    @Test
    void build_oneIssuePerSubmittedCategory_withOoTotal() {
        Result r1 = result("Code is inactive.", "expr1", category("inactive_code", false));
        Result r2 = result("Unable to validate.", "expr2", category("unable_to_validate_code", false));

        OperationOutcome oo = builder.build(List.of(r1, r2), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(2, oo.getIssue().size());
        int total = ((IntegerType) oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL).getValue()).getValue();
        assertEquals(2, total);
    }

    @Test
    void build_setsOperationOutcomeId() {
        Result r1 = result("Code is inactive.", "expr1", category("inactive_code", false));

        OperationOutcome oo = builder.build(List.of(r1), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertNotNull(oo.getIdElement().getIdPart());
        assertFalse(oo.getIdElement().getIdPart().isBlank());
    }

    @Test
    void build_issueCarriesSeverityCodeMessageAndCategoryExtension() {
        Result r1 = result("Code is inactive.", "expr1", category("inactive_code", false));

        OperationOutcome oo = builder.build(List.of(r1), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();
        OperationOutcome.OperationOutcomeIssueComponent issue = oo.getIssueFirstRep();

        assertEquals(OperationOutcome.IssueSeverity.ERROR, issue.getSeverity());
        assertEquals(OperationOutcome.IssueType.PROCESSING, issue.getCode());
        assertEquals("Code is inactive.", issue.getDetails().getText());
        CodeType cat = (CodeType) issue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL).getValue();
        assertEquals("inactive_code", cat.getValue());
    }

    @Test
    void build_detailsTextUsesFirstResultMessageForCategory() {
        Category shared = category("inactive_code", false);
        Result first = result("first message", "expr1", shared);
        Result second = result("second message", "expr2", shared);

        OperationOutcome oo = builder.build(List.of(first, second), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(1, oo.getIssue().size());
        assertEquals("first message", oo.getIssueFirstRep().getDetails().getText());
    }

    @Test
    void build_distinctCategoryInstancesWithSameId_produceASingleIssue() {
        // Category defines no equals/hashCode, so grouping by the entity would treat these two instances
        // as different categories and emit a duplicate issue, inflating oo-total. Each category(...) call
        // deliberately returns a NEW instance, mimicking categories loaded in separate persistence
        // contexts.
        Result r1 = result("first message", "expr1", category("inactive_code", false));
        Result r2 = result("second message", "expr2", category("inactive_code", false));

        OperationOutcome oo = builder.build(List.of(r1, r2), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(1, oo.getIssue().size(), "Same category id must yield exactly one issue");
        int total = ((IntegerType) oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL).getValue()).getValue();
        assertEquals(1, total);

        OperationOutcome.OperationOutcomeIssueComponent issue = oo.getIssueFirstRep();
        CodeType cat = (CodeType) issue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL).getValue();
        assertEquals("inactive_code", cat.getValue());
        assertEquals("first message", issue.getDetails().getText());

        // Both results' findings must aggregate onto the single issue.
        List<String> expressions = expressionStrings(issue);
        assertTrue(expressions.contains("expr1"));
        assertTrue(expressions.contains("expr2"));
    }

    @Test
    void build_oneResultMappingToMultipleSubmittedCategories_producesAnIssuePerCategory() {
        Result r = result("msg", "expr", category("cat_a", false), category("cat_b", false));

        OperationOutcome oo = builder.build(List.of(r), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(2, oo.getIssue().size());
    }

    // -------------------------------------------------------------------------
    // Grouping by source profile (LEGLINK-1172)
    // -------------------------------------------------------------------------

    private static final String LAB_PROFILE = "http://example.org/StructureDefinition/observation-lab|2.0.0";
    private static final String VITALS_PROFILE = "http://example.org/StructureDefinition/observation-vitals|2.0.0";

    private Result result(String message, String expression, String profile, Category... categories) {
        Result result = result(message, expression, categories);
        result.setProfile(profile);
        return result;
    }

    private String profileOf(OperationOutcome.OperationOutcomeIssueComponent issue) {
        Extension extension = issue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_PROFILE_URL);
        return extension == null ? null : ((CanonicalType) extension.getValue()).getValue();
    }

    @Test
    void build_sameCategoryDifferentProfiles_producesAnIssuePerProfile() {
        Category shared = category("missing_interpretation", false);
        Result lab1 = result("lab message 1", "expr1", LAB_PROFILE, shared);
        Result vitals = result("vitals message", "expr2", VITALS_PROFILE, shared);
        Result lab2 = result("lab message 2", "expr3", LAB_PROFILE, shared);

        OperationOutcome oo = builder.build(List.of(lab1, vitals, lab2), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(2, oo.getIssue().size());
        int total = ((IntegerType) oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL).getValue()).getValue();
        assertEquals(2, total);

        OperationOutcome.OperationOutcomeIssueComponent labIssue = oo.getIssue().get(0);
        assertEquals(LAB_PROFILE, profileOf(labIssue));
        assertEquals("lab message 1", labIssue.getDetails().getText());
        assertTrue(expressionStrings(labIssue).containsAll(List.of("expr1", "expr3")));
        assertFalse(expressionStrings(labIssue).contains("expr2"));

        OperationOutcome.OperationOutcomeIssueComponent vitalsIssue = oo.getIssue().get(1);
        assertEquals(VITALS_PROFILE, profileOf(vitalsIssue));
        assertEquals("vitals message", vitalsIssue.getDetails().getText());
        assertEquals("missing_interpretation",
                ((CodeType) vitalsIssue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL).getValue()).getValue());
    }

    @Test
    void build_findingsWithNoProfile_areEmittedWithoutProfileExtension() {
        Category shared = category("inactive_code", false);
        Result noProfile1 = result("no profile 1", "expr1", (String) null, shared);
        Result lab = result("lab", "expr2", LAB_PROFILE, shared);
        Result noProfile2 = result("no profile 2", "expr3", (String) null, shared);

        OperationOutcome oo = builder.build(List.of(noProfile1, lab, noProfile2), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(2, oo.getIssue().size());
        OperationOutcome.OperationOutcomeIssueComponent noProfileIssue = oo.getIssue().get(0);
        assertNull(profileOf(noProfileIssue));
        assertTrue(expressionStrings(noProfileIssue).containsAll(List.of("expr1", "expr3")));
        assertEquals(LAB_PROFILE, profileOf(oo.getIssue().get(1)));
    }

    @Test
    void build_includesSubmittedCategoriesRegardlessOfAcceptable() {
        Result submitted = result("included", "expr1", category("submitted", true, true));
        Result nonSubmitted = result("excluded", "expr2", category("not-submitted", false, false));

        OperationOutcome oo = builder.build(List.of(submitted, nonSubmitted), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(1, oo.getIssue().size());
        CodeType cat = (CodeType) oo.getIssueFirstRep()
                .getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL).getValue();
        assertEquals("submitted", cat.getValue());
        int total = ((IntegerType) oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL).getValue()).getValue();
        assertEquals(1, total);
    }

    @Test
    void build_resultWithMixedSubmitCategories_emitsOnlySubmittedCategory() {
        Result result = result("message", "expr",
                category("submitted", false, true),
                category("not-submitted", false, false));

        OperationOutcome oo = builder.build(List.of(result), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        assertEquals(1, oo.getIssue().size());
        CodeType category = (CodeType) oo.getIssueFirstRep()
                .getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL).getValue();
        assertEquals("submitted", category.getValue());
        int total = ((IntegerType) oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL).getValue()).getValue();
        assertEquals(1, total);
    }

    @Test
    void build_noSubmittedFindings_returnsEmpty() {
        Result nonSubmitted = result("not submitted", "expr", category("not-submitted", false, false));

        assertTrue(builder.build(List.of(nonSubmitted), MEASURE_REPORT, PATIENT_ID, true).isEmpty());
    }

    @Test
    void build_resultWithNullCategories_isIgnored() {
        Result result = new Result();
        result.setCategories(null);

        assertTrue(builder.build(List.of(result), MEASURE_REPORT, PATIENT_ID, true).isEmpty());
    }

    // -------------------------------------------------------------------------
    // Expressions (WriteExpressionsInOperationOutcome)
    // -------------------------------------------------------------------------

    @Test
    void build_writeExpressionsTrue_addsMeasureReportLocatorThenResultExpressions() {
        Category shared = category("inactive_code", false);
        Result r1 = result("msg1", "Bundle.entry[14].resource.ofType(Condition).code.coding[0]", shared);
        Result r2 = result("msg2", "Bundle.entry[27].resource.ofType(Observation).code.coding[0]", shared);

        OperationOutcome oo = builder.build(List.of(r1, r2), MEASURE_REPORT, PATIENT_ID, true).orElseThrow();

        List<String> expressions = expressionStrings(oo.getIssueFirstRep());
        assertEquals(3, expressions.size());
        assertEquals(String.format(PreQualOperationOutcomeBuilder.MEASURE_REPORT_LOCATOR, 0, MEASURE_REPORT_ID),
                expressions.get(0));
        assertEquals("Bundle.entry[14].resource.ofType(Condition).code.coding[0]", expressions.get(1));
        assertEquals("Bundle.entry[27].resource.ofType(Observation).code.coding[0]", expressions.get(2));
    }

    @Test
    void build_writeExpressionsFalse_omitsAllExpressions() {
        Result r1 = result("msg", "expr", category("inactive_code", false));

        OperationOutcome oo = builder.build(List.of(r1), MEASURE_REPORT, PATIENT_ID, false).orElseThrow();

        assertTrue(oo.getIssueFirstRep().getExpression().isEmpty());
    }

    @Test
    void build_noMeasureReportRef_omitsLocatorButKeepsResultExpressions() {
        Result r1 = result("msg", "result-expr", category("inactive_code", false));

        OperationOutcome oo = builder.build(List.of(r1), null, PATIENT_ID, true).orElseThrow();

        List<String> expressions = expressionStrings(oo.getIssueFirstRep());
        assertEquals(List.of("result-expr"), expressions);
    }

    @Test
    void build_measureReportWithNullId_omitsLocatorButKeepsResultExpressions() {
        // A MeasureReport with no id resolves to a non-null ref whose id is null. Formatting that would
        // emit where(id = 'null') — valid FHIRPath that resolves to nothing, i.e. a silently dead locator
        // in submitted output. The locator must be omitted instead.
        Result r1 = result("msg", "result-expr", category("inactive_code", false));
        PreQualOperationOutcomeBuilder.MeasureReportRef ref =
                new PreQualOperationOutcomeBuilder.MeasureReportRef(0, null);

        OperationOutcome oo = builder.build(List.of(r1), ref, PATIENT_ID, true).orElseThrow();

        List<String> expressions = expressionStrings(oo.getIssueFirstRep());
        assertEquals(List.of("result-expr"), expressions);
        assertFalse(expressions.stream().anyMatch(e -> e.contains("null")),
                "Locator must not be emitted with a null id");
    }

    // -------------------------------------------------------------------------
    // MeasureReport resolution (index + id)
    // -------------------------------------------------------------------------

    @Test
    void resolveMeasureReport_measureReportWithoutId_yieldsRefWithNullId() {
        // Pins the source of the null id the builder has to defend against.
        Bundle bundle = new Bundle();
        bundle.addEntry().setResource(new MeasureReport());

        PreQualOperationOutcomeBuilder.MeasureReportRef ref = builder.resolveMeasureReport(bundle);

        assertNotNull(ref);
        assertEquals(0, ref.index());
        assertNull(ref.id());
    }

    @Test
    void resolveMeasureReport_returnsIndexAndIdWhenFirstEntry() {
        Bundle bundle = new Bundle();
        MeasureReport measureReport = new MeasureReport();
        measureReport.setId("report-abc");
        bundle.addEntry().setResource(measureReport);

        PreQualOperationOutcomeBuilder.MeasureReportRef ref = builder.resolveMeasureReport(bundle);

        assertNotNull(ref);
        assertEquals(0, ref.index());
        assertEquals("report-abc", ref.id());
    }

    @Test
    void resolveMeasureReport_findsMeasureReportAtNonZeroEntryIndex() {
        // Regression: the locator used to hard-code Bundle.entry[0]. The aggregator happens to write the
        // MeasureReport first today, but if it is anywhere else the locator must follow it.
        Bundle bundle = new Bundle();
        bundle.addEntry().setResource(new org.hl7.fhir.r4.model.Patient());
        bundle.addEntry().setResource(new org.hl7.fhir.r4.model.Encounter());
        MeasureReport measureReport = new MeasureReport();
        measureReport.setId("report-xyz");
        bundle.addEntry().setResource(measureReport);

        PreQualOperationOutcomeBuilder.MeasureReportRef ref = builder.resolveMeasureReport(bundle);

        assertNotNull(ref);
        assertEquals(2, ref.index());
        assertEquals("report-xyz", ref.id());
    }

    @Test
    void build_locatorCarriesBothTheEntryPositionAndTheId() {
        // The MVP form, and the form every other expression in the outcome takes: the position locates the
        // entry, where(id = ...) says which record is meant, so a reader of the submitted NDJSON - which
        // holds bare resources and no bundle - can still identify it, and a stale position selects nothing
        // rather than the wrong record. LEGLINK-1495.
        Result r1 = result("msg", "result-expr", category("inactive_code", false));
        PreQualOperationOutcomeBuilder.MeasureReportRef ref =
                new PreQualOperationOutcomeBuilder.MeasureReportRef(3, "report-xyz");

        OperationOutcome oo = builder.build(List.of(r1), ref, PATIENT_ID, true).orElseThrow();

        String locator = expressionStrings(oo.getIssueFirstRep()).get(0);
        assertEquals(
                "Bundle.entry[3].resource.ofType(MeasureReport).where(id = 'report-xyz').extension[0]",
                locator);
        assertFalse(locator.contains("entry[0]"), "Locator must not fall back to entry[0]");
    }

    // -------------------------------------------------------------------------
    // Outcome-level extensions: the qualifying patient
    // -------------------------------------------------------------------------

    @Test
    void build_writesQualifyingPatientReferenceOnTheOutcome() {
        Result r1 = result("msg", "expr", category("inactive_code", false));

        OperationOutcome oo = builder.build(List.of(r1), MEASURE_REPORT, PATIENT_ID, true)
                .orElseThrow();

        Extension extension =
                oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_QUALIFYING_PATIENT_URL);
        assertNotNull(extension, "The outcome must name the patient it describes");
        assertEquals("Patient/" + PATIENT_ID, ((Reference) extension.getValue()).getReference());
    }

    @Test
    void build_omitsQualifyingPatientWhenNoPatientId() {
        Result r1 = result("msg", "expr", category("inactive_code", false));

        OperationOutcome oo = builder.build(List.of(r1), MEASURE_REPORT, null, true)
                .orElseThrow();

        assertNull(oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_QUALIFYING_PATIENT_URL),
                "A missing patient id must omit the extension, not emit Patient/null");
    }

    @Test
    void build_doesNotRepeatQualifyingPatientOnEachIssue() {
        // One outcome describes one patient, so the value cannot differ between its issues; a per-issue
        // copy would state the same fact once per category.
        Result lab = result("msg", "expr", category("inactive_code", false));
        Result other = result("other", "expr2", category("missing_location_period", false));

        OperationOutcome oo = builder.build(List.of(lab, other), MEASURE_REPORT, PATIENT_ID, true)
                .orElseThrow();

        assertEquals(2, oo.getIssue().size());
        for (OperationOutcome.OperationOutcomeIssueComponent issue : oo.getIssue()) {
            assertNull(issue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_QUALIFYING_PATIENT_URL),
                    "The patient belongs on the outcome, not on every issue");
        }
    }

    @Test
    void resolveMeasureReport_returnsNullWhenNoMeasureReport() {
        Bundle bundle = new Bundle();
        bundle.addEntry().setResource(new org.hl7.fhir.r4.model.Patient());

        assertNull(builder.resolveMeasureReport(bundle));
    }

    @Test
    void resolveMeasureReport_nullBundle_returnsNull() {
        assertNull(builder.resolveMeasureReport(null));
    }

    @Test
    void build_emptyResults_returnsEmpty() {
        assertTrue(builder.build(Collections.emptyList(), MEASURE_REPORT, PATIENT_ID, true).isEmpty());
    }

    // -------------------------------------------------------------------------
    // Serialised shape
    // -------------------------------------------------------------------------

    @Test
    void build_serialisesTheOutcomeExtensionsAsReferenceObjects() {
        // Proven through the serialiser, not the object model. A FHIR valueReference is an object with a
        // `reference` member; written as the bare string "Patient/..." - as the first draft of the spec
        // had it - nothing downstream could parse it, and HAPI cannot emit it at all.
        Result r1 = result("msg", "Bundle.entry[0].resource.ofType(Observation).code",
                category("inactive_code", false));

        OperationOutcome oo = builder
                .build(List.of(r1), MEASURE_REPORT, PATIENT_ID, true)
                .orElseThrow();
        String json = FHIR_CONTEXT.newJsonParser().encodeResourceToString(oo);

        assertTrue(json.contains("\"valueReference\":{\"reference\":\"Patient/patient-1\"}"), json);
        assertTrue(json.contains(PreQualOperationOutcomeBuilder.PQ_QUALIFYING_PATIENT_URL), json);

        // And survives a round trip, which is what a downstream reader actually does with it.
        OperationOutcome reparsed =
                (OperationOutcome) FHIR_CONTEXT.newJsonParser().parseResource(json);
        assertEquals(1, reparsed.getExtensionsByUrl(
                PreQualOperationOutcomeBuilder.PQ_QUALIFYING_PATIENT_URL).size());
    }

    // -------------------------------------------------------------------------
    // buildFromRubric: one issue per failed rubric check
    // -------------------------------------------------------------------------

    private static final String CATEGORY_CHECK = "diagnosticreport-category-required";
    private static final String CODE_CHECK = "diagnosticreport-code-required";

    /** A MeasureReport at entry 0, then DiagnosticReports dr-1 and dr-2 at entries 1 and 2. */
    private Bundle rubricBundle() {
        Bundle bundle = new Bundle();
        MeasureReport measureReport = new MeasureReport();
        measureReport.setId(MEASURE_REPORT_ID);
        bundle.addEntry().setResource(measureReport);
        for (String id : List.of("dr-1", "dr-2")) {
            DiagnosticReport report = new DiagnosticReport();
            report.setId(id);
            bundle.addEntry().setResource(report);
        }
        return bundle;
    }

    private FindingDto finding(String checkId, Severity severity, String location) {
        return FindingDto.builder()
                .checkId(checkId)
                .severity(severity)
                .location(location)
                .build();
    }

    private FindingDto finding(String checkId, Severity severity, String location, String expression,
                               PiqiDimension dimension) {
        FindingDto finding = finding(checkId, severity, location);
        finding.setExpression(expression);
        finding.setDimension(dimension);
        return finding;
    }

    private void assertAllOk(Optional<OperationOutcome> built) {
        OperationOutcome oo = built.orElseThrow();
        assertEquals(1, oo.getIssue().size());
        OperationOutcome.OperationOutcomeIssueComponent issue = oo.getIssue().get(0);
        assertEquals(OperationOutcome.IssueSeverity.INFORMATION, issue.getSeverity());
        assertEquals(OperationOutcome.IssueType.INFORMATIONAL, issue.getCode());
        assertEquals("All OK", issue.getDetails().getText());
        assertNull(issue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL));
        assertTrue(issue.getExpression().isEmpty());
        assertEquals(1, ((IntegerType) oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL).getValue())
                .getValue());
        assertEquals("Patient/" + PATIENT_ID, ((Reference) oo.getExtensionByUrl(
                PreQualOperationOutcomeBuilder.PQ_QUALIFYING_PATIENT_URL).getValue()).getReference());
    }

    private Map<String, RubricCheckInfo> rubricChecks() {
        return Map.of(
                CATEGORY_CHECK, new RubricCheckInfo(Severity.ERROR, "Missing category."),
                CODE_CHECK, new RubricCheckInfo(Severity.WARNING, "Missing code."));
    }

    private OperationOutcome buildFromRubric(List<FindingDto> findings) {
        return builder.buildFromRubric(findings, rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, true)
                .orElseThrow();
    }

    private String issueCategory(OperationOutcome.OperationOutcomeIssueComponent issue) {
        return ((CodeType) issue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL).getValue())
                .getValue();
    }

    @Test
    void buildFromRubric_oneIssuePerFailedCheck_withTheCheckIdAsPqIssueCat() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1"),
                finding(CODE_CHECK, Severity.WARNING, "DiagnosticReport/dr-1"),
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-2")));

        assertEquals(2, oo.getIssue().size());
        assertEquals(CATEGORY_CHECK, issueCategory(oo.getIssue().get(0)));
        assertEquals(CODE_CHECK, issueCategory(oo.getIssue().get(1)));
        int total = ((IntegerType) oo.getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL).getValue())
                .getValue();
        assertEquals(2, total);
        assertEquals("Patient/" + PATIENT_ID, ((Reference) oo.getExtensionByUrl(
                PreQualOperationOutcomeBuilder.PQ_QUALIFYING_PATIENT_URL).getValue()).getReference());
    }

    @Test
    void buildFromRubric_eachFindingBecomesALocatorForItsResource_afterTheMeasureReportLocator() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1"),
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-2")));

        assertEquals(List.of(
                        String.format(PreQualOperationOutcomeBuilder.MEASURE_REPORT_LOCATOR, 0, MEASURE_REPORT_ID),
                        "Bundle.entry[1].resource.ofType(DiagnosticReport).where(id = 'dr-1')",
                        "Bundle.entry[2].resource.ofType(DiagnosticReport).where(id = 'dr-2')"),
                expressionStrings(oo.getIssue().get(0)));
    }

    @Test
    void buildFromRubric_expressionIsTheChecksExpressionAnchoredOnItsResource() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1",
                        "DiagnosticReport.category.exists()", PiqiDimension.CONFORMANCE),
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-2",
                        "DiagnosticReport.result.all(reference.exists() and resolve().is(Observation))",
                        PiqiDimension.CONFORMANCE)));

        assertEquals(List.of(
                        String.format(PreQualOperationOutcomeBuilder.MEASURE_REPORT_LOCATOR, 0, MEASURE_REPORT_ID),
                        "Bundle.entry[1].resource.ofType(DiagnosticReport).where(id = 'dr-1').category.exists()",
                        "Bundle.entry[2].resource.ofType(DiagnosticReport).where(id = 'dr-2')"
                                + ".result.all(reference.exists() and resolve().is(Observation))"),
                expressionStrings(oo.getIssue().get(0)));
    }

    @Test
    void buildFromRubric_expressionNotStartingWithTheResourceType_staysAtTheResource() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1", "%resource.category", null)));

        assertEquals("Bundle.entry[1].resource.ofType(DiagnosticReport).where(id = 'dr-1')",
                expressionStrings(oo.getIssue().get(0)).get(1));
    }

    @Test
    void buildFromRubric_fhirConformanceFinding_keepsItsInstanceAnchoredExpression() {
        String anchored = "Bundle.entry[2].resource.ofType(DiagnosticReport).where(id = 'dr-2').status";
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "Bundle.entry[2].resource.ofType(DiagnosticReport).status",
                        anchored, PiqiDimension.CONFORMANCE)));

        assertEquals(List.of(
                        String.format(PreQualOperationOutcomeBuilder.MEASURE_REPORT_LOCATOR, 0, MEASURE_REPORT_ID),
                        anchored),
                expressionStrings(oo.getIssue().get(0)));
    }

    @Test
    void buildFromRubric_fhirConformanceFindingWithoutAnId_hasNoExpression() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "Bundle.entry[2].resource.ofType(DiagnosticReport).status",
                        "Bundle.entry[2].resource.ofType(DiagnosticReport).status", PiqiDimension.CONFORMANCE)));

        assertEquals(1, oo.getIssue().get(0).getExpression().size());
    }

    @Test
    void buildFromRubric_emittedSeverityDecides_evenWithoutOriginalSeverityInTheResponse() {
        FindingDto lowered = finding(CATEGORY_CHECK, Severity.INFORMATION, "DiagnosticReport/dr-1");
        lowered.setEmittedSeverity(Severity.ERROR);
        FindingDto raised = finding(CODE_CHECK, Severity.ERROR, "DiagnosticReport/dr-1");
        raised.setEmittedSeverity(Severity.INFORMATION);

        OperationOutcome oo = buildFromRubric(List.of(lowered, raised));

        assertEquals(1, oo.getIssue().size());
        assertEquals(CATEGORY_CHECK, issueCategory(oo.getIssue().get(0)));
    }

    @Test
    void buildFromRubric_twoFindingsOnOneResource_keepBothExpressions() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1"),
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1")));

        assertEquals(3, oo.getIssue().get(0).getExpression().size());
    }

    @Test
    void buildFromRubric_findingNamingNoResourceInTheBundle_hasNoExpression() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/not-there"),
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport"),
                finding(CATEGORY_CHECK, Severity.ERROR, null)));

        assertEquals(List.of(String.format(PreQualOperationOutcomeBuilder.MEASURE_REPORT_LOCATOR, 0, MEASURE_REPORT_ID)),
                expressionStrings(oo.getIssue().get(0)));
    }

    @Test
    void buildFromRubric_detailsTextIsTheChecksFailureMessage() {
        OperationOutcome oo = buildFromRubric(List.of(finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1")));

        assertEquals("Missing category.", oo.getIssue().get(0).getDetails().getText());
    }

    @Test
    void buildFromRubric_checkWithoutAFailureMessage_hasNoDetails() {
        Map<String, RubricCheckInfo> checks = Map.of(
                CATEGORY_CHECK, new RubricCheckInfo(Severity.ERROR, null),
                CODE_CHECK, new RubricCheckInfo(Severity.ERROR, "  "));

        OperationOutcome oo = builder.buildFromRubric(List.of(
                        finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1"),
                        finding(CODE_CHECK, Severity.ERROR, "DiagnosticReport/dr-1"),
                        finding("unknown-check", Severity.ERROR, "DiagnosticReport/dr-1")),
                checks, rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, true).orElseThrow();

        assertEquals(3, oo.getIssue().size());
        oo.getIssue().forEach(issue -> assertFalse(issue.hasDetails()));
    }

    @Test
    void buildFromRubric_writeDetailsOff_hasNoDetails() {
        OperationOutcome oo = builder.buildFromRubric(
                        List.of(finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1")),
                        rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, false)
                .orElseThrow();

        assertFalse(oo.getIssue().get(0).hasDetails());
        assertEquals(CATEGORY_CHECK, issueCategory(oo.getIssue().get(0)));
    }

    @ParameterizedTest
    @CsvSource({
            "CONFORMANCE, REQUIRED",
            "COMPLETENESS, REQUIRED",
            "TERMINOLOGY, VALUE",
            "PLAUSIBILITY, VALUE",
            "CURRENCY, VALUE"
    })
    void buildFromRubric_codeComesFromTheChecksDimension(PiqiDimension dimension,
                                                          OperationOutcome.IssueType expected) {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1", null, dimension)));

        assertEquals(expected, oo.getIssue().get(0).getCode());
    }

    @Test
    void buildFromRubric_severityComesFromTheCheck_noDimensionCodeIsProcessing() {
        OperationOutcome oo = buildFromRubric(List.of(finding(CODE_CHECK, Severity.WARNING, "DiagnosticReport/dr-1")));

        OperationOutcome.OperationOutcomeIssueComponent issue = oo.getIssue().get(0);
        assertEquals(OperationOutcome.IssueSeverity.WARNING, issue.getSeverity());
        assertEquals(OperationOutcome.IssueType.PROCESSING, issue.getCode());
    }

    @Test
    void buildFromRubric_checkNotFound_takesTheWorstFindingSeverity() {
        OperationOutcome oo = builder.buildFromRubric(List.of(
                        finding("unknown-check", Severity.WARNING, "DiagnosticReport/dr-1"),
                        finding("unknown-check", Severity.ERROR, "DiagnosticReport/dr-2")),
                Map.of(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, true).orElseThrow();

        assertEquals(OperationOutcome.IssueSeverity.ERROR, oo.getIssue().get(0).getSeverity());
    }

    @Test
    void buildFromRubric_informationFindingsAreLeftOut() {
        OperationOutcome oo = buildFromRubric(List.of(
                finding(CATEGORY_CHECK, Severity.INFORMATION, "DiagnosticReport/dr-1"),
                finding(CODE_CHECK, Severity.ERROR, "DiagnosticReport/dr-1")));

        assertEquals(1, oo.getIssue().size());
        assertEquals(CODE_CHECK, issueCategory(oo.getIssue().get(0)));
    }

    @Test
    void buildFromRubric_onlyInformationFindings_isAllOk() {
        assertAllOk(builder.buildFromRubric(
                List.of(finding(CATEGORY_CHECK, Severity.INFORMATION, "DiagnosticReport/dr-1")),
                rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, true));
    }

    @Test
    void buildFromRubric_usesTheSeverityTheCheckEmitted_notACategoryOverride() {
        FindingDto lowered = finding(CATEGORY_CHECK, Severity.INFORMATION, "DiagnosticReport/dr-1");
        lowered.setOriginalSeverity(Severity.ERROR);

        assertEquals(1, buildFromRubric(List.of(lowered)).getIssue().size());
    }

    @Test
    void buildFromRubric_findingWithoutACheckId_isLeftOut() {
        assertAllOk(builder.buildFromRubric(List.of(finding(null, Severity.ERROR, "DiagnosticReport/dr-1")),
                rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, true));
    }

    @Test
    void buildFromRubric_writeExpressionsOff_hasNoExpressions() {
        OperationOutcome oo = builder.buildFromRubric(List.of(finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1")),
                rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, false, true).orElseThrow();

        assertTrue(oo.getIssue().get(0).getExpression().isEmpty());
    }

    @Test
    void buildFromRubric_noProfileExtension() {
        OperationOutcome oo = buildFromRubric(List.of(finding(CATEGORY_CHECK, Severity.ERROR, "DiagnosticReport/dr-1")));

        assertNull(oo.getIssue().get(0).getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_PROFILE_URL));
    }

    @Test
    void buildFromRubric_nullOrEmptyFindings_isAllOk() {
        assertAllOk(builder.buildFromRubric(
                null, rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, true));
        assertAllOk(builder.buildFromRubric(
                List.of(), rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, true));
    }

    @Test
    void buildFromRubric_allOk_keepsItsTextWithDetailsOff() {
        OperationOutcome oo = builder.buildFromRubric(
                List.of(), rubricChecks(), rubricBundle(), MEASURE_REPORT, PATIENT_ID, true, false).orElseThrow();

        assertEquals("All OK", oo.getIssue().get(0).getDetails().getText());
    }
}
