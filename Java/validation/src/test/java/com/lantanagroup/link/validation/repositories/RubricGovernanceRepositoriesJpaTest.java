package com.lantanagroup.link.validation.repositories;

import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.fasterxml.jackson.databind.ObjectMapper;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.boot.test.autoconfigure.orm.jpa.TestEntityManager;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Import;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Sort;

import java.time.OffsetDateTime;
import java.util.List;
import java.util.UUID;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * JPA-slice coverage for the rubric-governance repositories' custom finders and guarded bulk updates
 * against a real Hibernate session, matching the H2/MSSQLServer-compatibility-mode pattern used by
 * {@code CategoryInitializationJpaTest}. Mocked-repository unit tests elsewhere (e.g. RubricRegistryServiceTest)
 * cover the calling services but never execute these queries for real.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricgovernance;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricGovernanceRepositoriesJpaTest.Config.class)
class RubricGovernanceRepositoriesJpaTest {

    private static final List<String> EXPECTED_EXECUTION_ERROR_CODES = List.of(
            "check-execution-error",
            "custom-check-not-found",
            "custom-check-error",
            "fhirpath-evaluation-error");

    @TestConfiguration
    static class Config {
        /** Required by MatcherConverter, which Hibernate resolves from the application context
         * when it bootstraps the persistence unit (it scans every entity, not just this test's). */
        @Bean
        ObjectMapper objectMapper() {
            return new ObjectMapper();
        }
    }

    @Autowired
    private TestEntityManager entityManager;
    @Autowired
    private RubricRepository rubricRepository;
    @Autowired
    private RubricVersionRepository versionRepository;
    @Autowired
    private RubricCheckRepository checkRepository;
    @Autowired
    private RubricLifecycleEventRepository lifecycleEventRepository;
    @Autowired
    private RubricResultRepository resultRepository;
    @Autowired
    private RubricFindingRepository findingRepository;

    private void persistRubric(String id) {
        entityManager.persistAndFlush(Rubric.builder().rubricId(id).title(id).owner("qa").build());
    }

    private RubricVersion persistVersion(String rubricId, String semver, RubricVersionStatus status) {
        RubricVersion version = RubricVersion.builder()
                .rubricId(rubricId).semver(semver).status(status).checksum("checksum-" + semver).build();
        return entityManager.persistAndFlush(version);
    }

    private RubricCheck persistCheck(Long rubricVersionId, String localId, int ordinal, boolean deleted) {
        RubricCheck check = RubricCheck.builder()
                .rubricVersionId(rubricVersionId)
                .checkLocalId(localId)
                .type(CheckType.CUSTOM)
                .dimension(PiqiDimension.CONFORMANCE)
                .ordinal(ordinal)
                .enabled(true)
                .deleted(deleted)
                .build();
        return entityManager.persistAndFlush(check);
    }

    private void persistEvent(String rubricId, RubricLifecycleAction action, OffsetDateTime occurredAt) {
        entityManager.persistAndFlush(RubricLifecycleEvent.builder()
                .rubricId(rubricId).semver("1.0.0").action(action).occurredAt(occurredAt).build());
    }

    private RubricResult persistResult(
            RubricVersion version,
            String facilityId,
            String reportId,
            String patientId) {

        OffsetDateTime now = OffsetDateTime.now();

        RubricResult result = RubricResult.builder()
                .requestId(UUID.randomUUID())
                .rubricId(version.getRubricId())
                .rubricVersionId(version.getRubricVersionId())
                .facilityId(facilityId)
                .reportId(reportId)
                .patientId(patientId)
                .status(RubricResultStatus.ACCEPTABLE)
                .requestedAt(now.minusSeconds(1))
                .completedAt(now)
                .durationMs(1000L)
                .build();

        return entityManager.persistAndFlush(result);
    }

    private void persistFinding(
            RubricResult result,
            RubricCheck check,
            String code,
            Severity severity) {

        entityManager.persistAndFlush(RubricFinding.builder()
                .resultId(result.getResultId())
                .checkId(check.getCheckId())
                .dimension(PiqiDimension.CONFORMANCE)
                .severity(severity)
                .code(code)
                .message("Test finding")
                .build());
    }

    // ------------------------------------------------------------------
    // RubricRepository
    // ------------------------------------------------------------------

    @Test
    void findByVersionStatus_returnsOnlyRubricsWithAMatchingVersionStatus() {
        persistRubric("piqi.core");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistRubric("piqi.draftonly");
        persistVersion("piqi.draftonly", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        Page<Rubric> page = rubricRepository.findByVersionStatus(RubricVersionStatus.PUBLISHED, PageRequest.of(0, 10));

        assertThat(page.getContent()).extracting(Rubric::getRubricId).containsExactly("piqi.core");
    }

    // ------------------------------------------------------------------
    // RubricVersionRepository
    // ------------------------------------------------------------------

    @Test
    void findByRubricId_returnsEveryVersionOfThatRubric() {
        persistRubric("piqi.core");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistVersion("piqi.core", "2.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        assertThat(versionRepository.findByRubricIdAndDeletedFalse("piqi.core")).hasSize(2);
    }

    @Test
    void findByRubricIdAndStatus_filtersByStatus() {
        persistRubric("piqi.core");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistVersion("piqi.core", "2.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        List<RubricVersion> published = versionRepository.findByRubricIdAndStatusAndDeletedFalse("piqi.core", RubricVersionStatus.PUBLISHED);

        assertThat(published).extracting(RubricVersion::getSemver).containsExactly("1.0.0");
    }

    @Test
    void findByRubricIdAndSemver_returnsTheExactVersion() {
        persistRubric("piqi.core");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        entityManager.clear();

        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0")).isPresent();
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "9.9.9")).isEmpty();
    }

    @Test
    void findByRubricIdIn_batchLoadsVersionsForAPageOfRubrics() {
        persistRubric("piqi.core");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistRubric("piqi.other");
        persistVersion("piqi.other", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        List<RubricVersion> versions = versionRepository.findByRubricIdInAndDeletedFalse(List.of("piqi.core", "piqi.other"));

        assertThat(versions).extracting(RubricVersion::getRubricId)
                .containsExactlyInAnyOrder("piqi.core", "piqi.other");
    }

    @Test
    void findByRubricIdInAndStatus_combinesBothFilters() {
        persistRubric("piqi.core");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistRubric("piqi.other");
        persistVersion("piqi.other", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        List<RubricVersion> versions = versionRepository.findByRubricIdInAndStatusAndDeletedFalse(
                List.of("piqi.core", "piqi.other"), RubricVersionStatus.PUBLISHED);

        assertThat(versions).extracting(RubricVersion::getRubricId).containsExactly("piqi.core");
    }

    @Test
    void recordDryRun_updatesOnlyTheDryRunColumns() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();
        OffsetDateTime completedAt = OffsetDateTime.now();

        int updated = versionRepository.recordDryRun(
                version.getRubricVersionId(), RubricResultStatus.ACCEPTABLE, completedAt);
        entityManager.clear();

        assertThat(updated).isEqualTo(1);
        RubricVersion reloaded = versionRepository.findById(version.getRubricVersionId()).orElseThrow();
        assertThat(reloaded.getDryRunStatus()).isEqualTo(RubricResultStatus.ACCEPTABLE);
        assertThat(reloaded.getStatus()).isEqualTo(RubricVersionStatus.DRAFT);
    }

    @Test
    void publishIfStatus_flipsDraftToPublishedExactlyOnce() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();
        OffsetDateTime publishedAt = OffsetDateTime.now();

        int firstAttempt = versionRepository.publishIfStatus(version.getRubricVersionId(),
                RubricVersionStatus.DRAFT, "checksum-1.0.0", RubricVersionStatus.PUBLISHED, publishedAt, "qa");
        int secondAttempt = versionRepository.publishIfStatus(version.getRubricVersionId(),
                RubricVersionStatus.DRAFT, "checksum-1.0.0", RubricVersionStatus.PUBLISHED, publishedAt, "qa");

        assertThat(firstAttempt).isEqualTo(1);
        assertThat(secondAttempt).as("a second publish attempt must be a no-op once already published").isEqualTo(0);
        RubricVersion reloaded = versionRepository.findById(version.getRubricVersionId()).orElseThrow();
        assertThat(reloaded.getStatus()).isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(reloaded.getPublishedBy()).isEqualTo("qa");
    }

    @Test
    void retireIfPublished_flipsPublishedToRetiredExactlyOnce() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        entityManager.clear();
        OffsetDateTime retiredAt = OffsetDateTime.now();

        int firstAttempt = versionRepository.retireIfPublished(version.getRubricVersionId(),
                RubricVersionStatus.PUBLISHED, RubricVersionStatus.RETIRED, retiredAt, "qa");
        int secondAttempt = versionRepository.retireIfPublished(version.getRubricVersionId(),
                RubricVersionStatus.PUBLISHED, RubricVersionStatus.RETIRED, retiredAt, "qa");

        assertThat(firstAttempt).isEqualTo(1);
        assertThat(secondAttempt).as("a double retire must be a no-op").isEqualTo(0);
        RubricVersion reloaded = versionRepository.findById(version.getRubricVersionId()).orElseThrow();
        assertThat(reloaded.getStatus()).isEqualTo(RubricVersionStatus.RETIRED);
    }

    @Test
    void retireIfPublished_leavesADraftAlone() {
        persistRubric("piqi.core");
        RubricVersion draft = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        int updated = versionRepository.retireIfPublished(draft.getRubricVersionId(),
                RubricVersionStatus.PUBLISHED, RubricVersionStatus.RETIRED, OffsetDateTime.now(), "qa");

        assertThat(updated).as("only a published version is retired").isZero();
        assertThat(versionRepository.findById(draft.getRubricVersionId()).orElseThrow().getStatus())
                .isEqualTo(RubricVersionStatus.DRAFT);
    }

    // ------------------------------------------------------------------
    // RubricCheckRepository
    // ------------------------------------------------------------------

    @Test
    void findByRubricVersionIdAndDeletedFalseOrderByOrdinalAsc_ordersByOrdinalAndHidesDeleted() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        persistCheck(version.getRubricVersionId(), "c2", 2, false);
        persistCheck(version.getRubricVersionId(), "c1", 1, false);
        persistCheck(version.getRubricVersionId(), "c-deleted", 0, true);
        entityManager.clear();

        List<RubricCheck> checks =
                checkRepository.findByRubricVersionIdAndDeletedFalseOrderByOrdinalAsc(version.getRubricVersionId());

        assertThat(checks).extracting(RubricCheck::getCheckLocalId).containsExactly("c1", "c2");
    }

    @Test
    void softDeleteByRubricVersionId_flagsEveryLiveCheckForThatVersion() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        persistCheck(version.getRubricVersionId(), "c1", 0, false);
        persistCheck(version.getRubricVersionId(), "c2", 1, false);
        entityManager.clear();

        int updated = checkRepository.softDeleteByRubricVersionId(version.getRubricVersionId());
        entityManager.clear();

        assertThat(updated).isEqualTo(2);
        assertThat(checkRepository.findByRubricVersionIdAndDeletedFalseOrderByOrdinalAsc(version.getRubricVersionId()))
                .isEmpty();
    }

    // ------------------------------------------------------------------
    // RubricLifecycleEventRepository
    // ------------------------------------------------------------------

    @Test
    void findByRubricIdOrderByOccurredAtDesc_returnsNewestFirst() {
        persistRubric("piqi.core");
        persistEvent("piqi.core", RubricLifecycleAction.REGISTERED, OffsetDateTime.now().minusHours(2));
        persistEvent("piqi.core", RubricLifecycleAction.PUBLISHED, OffsetDateTime.now());
        entityManager.clear();

        List<RubricLifecycleEvent> events = lifecycleEventRepository.findByRubricIdOrderByOccurredAtDesc("piqi.core");

        assertThat(events).extracting(RubricLifecycleEvent::getAction)
                .containsExactly(RubricLifecycleAction.PUBLISHED, RubricLifecycleAction.REGISTERED);
    }

    // ------------------------------------------------------------------
    // RubricResultRepository / RubricFindingRepository
    // ------------------------------------------------------------------

    @Test
    void rubricResultAndFinding_derivedFindersRoundTrip() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        RubricCheck check = persistCheck(version.getRubricVersionId(), "c1", 0, false);
        UUID requestId = UUID.randomUUID();
        RubricResult result = RubricResult.builder()
                .requestId(requestId)
                .rubricId("piqi.core")
                .rubricVersionId(version.getRubricVersionId())
                .status(RubricResultStatus.ACCEPTABLE)
                .requestedAt(OffsetDateTime.now())
                .completedAt(OffsetDateTime.now())
                .durationMs(5)
                .build();
        result = entityManager.persistAndFlush(result);
        RubricFinding finding = RubricFinding.builder()
                .resultId(result.getResultId())
                .checkId(check.getCheckId())
                .dimension(PiqiDimension.CONFORMANCE)
                .severity(Severity.ERROR)
                .code("x")
                .message("m")
                .build();
        entityManager.persistAndFlush(finding);
        entityManager.clear();

        assertThat(resultRepository.findByRequestId(requestId)).isPresent();
        assertThat(findingRepository.findByResultId(result.getResultId())).hasSize(1);
    }

    @Test
    void findResultIdsByCodes_returnsDistinctMatchingResultIds() {
        persistRubric("piqi.core");

        RubricVersion version = persistVersion(
                "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        RubricCheck check = persistCheck(
                version.getRubricVersionId(), "c1", 0, false);

        RubricResult first = persistResult(version, "f1", "r1", "p1");
        RubricResult second = persistResult(version, "f1", "r1", "p2");
        RubricResult third = persistResult(version, "f1", "r1", "p3");
        RubricResult fourth = persistResult(version, "f1", "r1", "p4");
        RubricResult fifth = persistResult(version, "f1", "r1", "p5");
        RubricResult unrelated = persistResult(version, "f1", "r2", "p1");

        persistFinding(first, check,
                "check-execution-error", Severity.ERROR);

        persistFinding(first, check,
                "custom-check-error", Severity.WARNING);

        persistFinding(second, check,
                "terminology-code-invalid", Severity.ERROR);

        persistFinding(third, check,
                "custom-check-not-found", Severity.WARNING);

        persistFinding(fourth, check,
                "custom-check-error", Severity.ERROR);

        persistFinding(fifth, check,
                "fhirpath-evaluation-error", Severity.ERROR);

        persistFinding(unrelated, check,
                "check-execution-error", Severity.ERROR);

        entityManager.clear();

        List<Long> resultIds = findingRepository.findResultIdsByCodes(
                List.of(
                        first.getResultId(),
                        second.getResultId(),
                        third.getResultId(),
                        fourth.getResultId(),
                        fifth.getResultId()),
                EXPECTED_EXECUTION_ERROR_CODES);

        assertThat(resultIds)
                .containsExactlyInAnyOrder(
                        first.getResultId(),
                        third.getResultId(),
                        fourth.getResultId(),
                        fifth.getResultId());
    }

    @Test
    void findResultIdsByCodes_returnsEmptyWhenNoFindingsMatch() {
        persistRubric("piqi.core");

        RubricVersion version = persistVersion(
                "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        RubricCheck check = persistCheck(
                version.getRubricVersionId(), "c1", 0, false);

        RubricResult result = persistResult(version, "f1", "r1", "p1");
        RubricResult resultWithoutFindings =
                persistResult(version, "f1", "r1", "p2");

        persistFinding(result, check,
                "terminology-code-invalid", Severity.ERROR);

        entityManager.clear();

        List<Long> resultIds = findingRepository.findResultIdsByCodes(
                List.of(
                        result.getResultId(),
                        resultWithoutFindings.getResultId()),
                EXPECTED_EXECUTION_ERROR_CODES);

        assertThat(resultIds).isEmpty();
    }

    @Test
    void findByFacilityIdAndReportId_returnsOnlyMatchingResults() {
        persistRubric("piqi.core");

        RubricVersion version = persistVersion(
                "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        RubricResult first = persistResult(version, "f1", "r1", "p1");
        RubricResult second = persistResult(version, "f1", "r1", "p2");

        persistResult(version, "f2", "r1", "p1");
        persistResult(version, "f1", "r2", "p1");

        entityManager.clear();

        Page<RubricResult> results =
                resultRepository.findByFacilityIdAndReportId(
                        "f1", "r1",
                        PageRequest.of(0, 10, Sort.by("resultId").ascending()));

        assertThat(results.getTotalElements()).isEqualTo(2);

        assertThat(results.getContent())
                .extracting(RubricResult::getResultId)
                .containsExactly(first.getResultId(), second.getResultId());
    }

    @Test
    void findByFacilityIdAndReportIdAndPatientId_filtersByPatient() {
        persistRubric("piqi.core");

        RubricVersion version = persistVersion(
                "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        RubricResult expected = persistResult(version, "f1", "r1", "p1");

        persistResult(version, "f1", "r1", "p2");
        persistResult(version, "f2", "r1", "p1");
        persistResult(version, "f1", "r2", "p1");

        entityManager.clear();

        Page<RubricResult> results =
                resultRepository.findByFacilityIdAndReportIdAndPatientId(
                        "f1", "r1", "p1",
                        PageRequest.of(0, 10, Sort.by("resultId").ascending()));

        assertThat(results.getTotalElements()).isEqualTo(1);

        assertThat(results.getContent())
                .extracting(RubricResult::getResultId)
                .containsExactly(expected.getResultId());
    }

    @Test
    void findByFacilityIdAndReportId_supportsPagination() {
        persistRubric("piqi.core");

        RubricVersion version = persistVersion(
                "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        RubricResult first = persistResult(version, "f1", "r1", "p1");
        RubricResult second = persistResult(version, "f1", "r1", "p2");
        RubricResult third = persistResult(version, "f1", "r1", "p3");

        entityManager.clear();

        Sort sort = Sort.by("resultId").ascending();

        Page<RubricResult> firstPage =
                resultRepository.findByFacilityIdAndReportId(
                        "f1", "r1", PageRequest.of(0, 2, sort));

        Page<RubricResult> secondPage =
                resultRepository.findByFacilityIdAndReportId(
                        "f1", "r1", PageRequest.of(1, 2, sort));

        assertThat(firstPage.getTotalElements()).isEqualTo(3);
        assertThat(firstPage.getTotalPages()).isEqualTo(2);

        assertThat(firstPage.getContent())
                .extracting(RubricResult::getResultId)
                .containsExactly(first.getResultId(), second.getResultId());

        assertThat(secondPage.getContent())
                .extracting(RubricResult::getResultId)
                .containsExactly(third.getResultId());
    }

    @Test
    void findByFacilityIdAndReportId_returnsEmptyForUnknownReport() {
        persistRubric("piqi.core");

        RubricVersion version = persistVersion(
                "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        persistResult(version, "f1", "r1", "p1");

        entityManager.clear();

        Page<RubricResult> results =
                resultRepository.findByFacilityIdAndReportId(
                        "f1", "unknown-report", PageRequest.of(0, 10));

        assertThat(results.getContent()).isEmpty();
        assertThat(results.getTotalElements()).isZero();
        assertThat(results.getTotalPages()).isZero();
    }

    @Test
    void publishIfStatus_refusesADraftWhoseDefinitionChanged() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        int updated = versionRepository.publishIfStatus(version.getRubricVersionId(), RubricVersionStatus.DRAFT,
                "checksum-of-what-was-checked", RubricVersionStatus.PUBLISHED, OffsetDateTime.now(), "qa");

        assertThat(updated).isZero();
        assertThat(versionRepository.findById(version.getRubricVersionId()).orElseThrow().getStatus())
                .isEqualTo(RubricVersionStatus.DRAFT);
    }

    @Test
    void replaceDraftIfUnchanged_replacesADraftAndClearsItsDryRunOnlyWhenTheDefinitionChanges() {
        persistRubric("piqi.core");
        RubricVersion version = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        versionRepository.recordDryRun(version.getRubricVersionId(), RubricResultStatus.ACCEPTABLE, OffsetDateTime.now());
        entityManager.clear();

        // same definition: the dry run still counts
        assertThat(versionRepository.replaceDraftIfUnchanged(version.getRubricVersionId(), RubricVersionStatus.DRAFT,
                "checksum-1.0.0", "checksum-1.0.0", "{}", null, null, null, null, null, OffsetDateTime.now(), "author"))
                .isEqualTo(1);
        assertThat(versionRepository.findById(version.getRubricVersionId()).orElseThrow().getDryRunCompletedAt()).isNotNull();

        // new definition: the dry run was against the old one
        assertThat(versionRepository.replaceDraftIfUnchanged(version.getRubricVersionId(), RubricVersionStatus.DRAFT,
                null, "checksum-new", "{\"new\":true}", null, null, null, null, null, OffsetDateTime.now(), "author"))
                .isEqualTo(1);
        RubricVersion reloaded = versionRepository.findById(version.getRubricVersionId()).orElseThrow();
        assertThat(reloaded.getChecksum()).isEqualTo("checksum-new");
        assertThat(reloaded.getDefinitionJson()).isEqualTo("{\"new\":true}");
        assertThat(reloaded.getDryRunCompletedAt()).isNull();
        assertThat(reloaded.getDryRunStatus()).isNull();
    }

    @Test
    void replaceDraftIfUnchanged_movesUpdatedOnlyWhenTheDefinitionChangesAndNeverTouchesCreatedBy() {
        persistRubric("piqi.core");
        RubricVersion version = entityManager.persistAndFlush(RubricVersion.builder()
                .rubricId("piqi.core").semver("1.0.0").status(RubricVersionStatus.DRAFT).checksum("checksum-1.0.0")
                .createdBy("creator").build());
        OffsetDateTime createdAt = version.getCreatedAt();
        assertThat(version.getUpdatedAt()).isEqualTo(createdAt);
        assertThat(version.getUpdatedBy()).isEqualTo("creator");
        entityManager.clear();

        // same definition: title and owner are written, the audit stays
        versionRepository.replaceDraftIfUnchanged(version.getRubricVersionId(), RubricVersionStatus.DRAFT, null,
                "checksum-1.0.0", "{}", null, null, null, "Core", "Team A", createdAt.plusHours(1), "editor");
        RubricVersion unchanged = versionRepository.findById(version.getRubricVersionId()).orElseThrow();
        assertThat(unchanged.getTitle()).isEqualTo("Core");
        assertThat(unchanged.getOwner()).isEqualTo("Team A");
        assertThat(unchanged.getUpdatedBy()).isEqualTo("creator");
        assertThat(unchanged.getUpdatedAt().toInstant()).isCloseTo(createdAt.toInstant(), org.assertj.core.api.Assertions.within(1, java.time.temporal.ChronoUnit.MILLIS));
        entityManager.clear();

        // new definition: the audit moves, createdBy does not
        OffsetDateTime changedAt = createdAt.plusHours(2);
        versionRepository.replaceDraftIfUnchanged(version.getRubricVersionId(), RubricVersionStatus.DRAFT, null,
                "checksum-new", "{}", null, null, null, "Core", "Team B", changedAt, "editor");
        RubricVersion changed = versionRepository.findById(version.getRubricVersionId()).orElseThrow();
        assertThat(changed.getOwner()).isEqualTo("Team B");
        assertThat(changed.getUpdatedBy()).isEqualTo("editor");
        assertThat(changed.getUpdatedAt().toInstant()).isCloseTo(changedAt.toInstant(), org.assertj.core.api.Assertions.within(1, java.time.temporal.ChronoUnit.MILLIS));
        assertThat(changed.getCreatedBy()).isEqualTo("creator");
    }

    @Test
    void replaceDraftIfUnchanged_touchesNothingOnAStaleChecksumOrAVersionNoLongerADraft() {
        persistRubric("piqi.core");
        RubricVersion draft = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        RubricVersion published = persistVersion("piqi.core", "2.0.0", RubricVersionStatus.PUBLISHED);
        entityManager.clear();

        // another save got there first: the checksum the caller read is gone
        assertThat(versionRepository.replaceDraftIfUnchanged(draft.getRubricVersionId(), RubricVersionStatus.DRAFT,
                "stale", "checksum-new", "{}", null, null, null, null, null, OffsetDateTime.now(), "author")).isZero();
        // published in the meantime: even with no checksum expected, a published row is never written back to DRAFT
        assertThat(versionRepository.replaceDraftIfUnchanged(published.getRubricVersionId(), RubricVersionStatus.DRAFT,
                null, "checksum-new", "{}", null, null, null, null, null, OffsetDateTime.now(), "author")).isZero();

        assertThat(versionRepository.findById(draft.getRubricVersionId()).orElseThrow().getChecksum()).isEqualTo("checksum-1.0.0");
        RubricVersion stillPublished = versionRepository.findById(published.getRubricVersionId()).orElseThrow();
        assertThat(stillPublished.getStatus()).isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(stillPublished.getChecksum()).isEqualTo("checksum-2.0.0");
    }
}
