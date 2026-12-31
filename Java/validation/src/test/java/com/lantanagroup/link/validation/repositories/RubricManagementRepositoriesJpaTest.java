package com.lantanagroup.link.validation.repositories;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.records.RubricSearch;
import org.junit.jupiter.api.DisplayName;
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
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * The queries behind the rubric management interface, run for real: the list's search, the owners, check
 * counts, the deletes behind deleting a draft, and the soft delete with the reads that skip what it marks. Same H2
 * setup as {@link RubricGovernanceRepositoriesJpaTest}.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricmanagement;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricManagementRepositoriesJpaTest.Config.class)
class RubricManagementRepositoriesJpaTest {

    @TestConfiguration
    static class Config {
        /** Hibernate resolves MatcherConverter from the context when it scans every entity. */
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

    private void persistRubric(String id, String title, String owner) {
        entityManager.persistAndFlush(Rubric.builder().rubricId(id).title(title).owner(owner).build());
    }

    private RubricVersion persistVersion(String rubricId, String semver, RubricVersionStatus status) {
        return entityManager.persistAndFlush(RubricVersion.builder()
                .rubricId(rubricId).semver(semver).status(status).checksum("checksum-" + semver).build());
    }

    private void persistCheck(Long rubricVersionId, String localId, boolean deleted) {
        entityManager.persistAndFlush(RubricCheck.builder()
                .rubricVersionId(rubricVersionId).checkLocalId(localId).type(CheckType.FHIRPATH)
                .dimension(PiqiDimension.CONFORMANCE).enabled(true).deleted(deleted).build());
    }

    private void persistEvent(String rubricId, RubricLifecycleAction action) {
        entityManager.persistAndFlush(RubricLifecycleEvent.builder().rubricId(rubricId).semver("1.0.0").action(action).build());
    }

    /** Three rubrics: one published with a draft, one only a draft, one only retired and without an owner. */
    private void persistThreeRubrics() {
        persistRubric("bare-minimum-requirements", "ACH Monthly Bare-Minimum Requirements", "lcg");
        persistVersion("bare-minimum-requirements", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistVersion("bare-minimum-requirements", "1.1.0", RubricVersionStatus.DRAFT);
        persistRubric("cross-measure-patient", "Cross-Measure Patient", "Lantana");
        persistVersion("cross-measure-patient", "0.3.0", RubricVersionStatus.DRAFT);
        persistRubric("old_100%", "Retired thing", null);
        persistVersion("old_100%", "1.0.0", RubricVersionStatus.RETIRED);
        entityManager.clear();
    }

    private List<String> search(RubricSearch search) {
        return rubricRepository.findAll(RubricSpecifications.matching(search), PageRequest.of(0, 10, Sort.by("rubricId")))
                .map(Rubric::getRubricId).getContent();
    }

    // ------------------------------------------------------------------
    // The list's search
    // ------------------------------------------------------------------

    @Test
    @DisplayName("version summaries carry every column but the definition JSON, from each summary query")
    void summariesLeaveOutTheDefinition() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion saved = entityManager.persistAndFlush(RubricVersion.builder()
                .rubricId("piqi.core").semver("1.0.0").status(RubricVersionStatus.PUBLISHED).checksum("abc")
                .definitionJson("{\"id\":\"piqi.core\",\"big\":\"" + "x".repeat(10_000) + "\"}")
                .dimensionsJson("[\"CONFORMANCE\"]").applicableContextJson("[]").scoringPolicyJson("{}")
                .title("Version title").owner("Version owner").createdBy("creator").publishedBy("publisher")
                .build());
        persistVersion("piqi.core", "1.1.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        List<List<RubricVersion>> reads = List.of(
                versionRepository.findSummariesByRubricId("piqi.core"),
                versionRepository.findSummariesByRubricIdAndStatus("piqi.core", RubricVersionStatus.PUBLISHED),
                versionRepository.findSummariesByRubricIdIn(List.of("piqi.core")),
                versionRepository.findSummariesByRubricIdInAndStatus(List.of("piqi.core"), RubricVersionStatus.PUBLISHED),
                versionRepository.findSummaries(RubricSpecifications.listedVersionsOf(List.of("piqi.core"),
                        new RubricSearch(Set.of(RubricVersionStatus.PUBLISHED), null, null, null))));
        for (List<RubricVersion> read : reads) {
            RubricVersion v = read.stream().filter(r -> r.getSemver().equals("1.0.0")).findFirst().orElseThrow();
            assertThat(v.getDefinitionJson()).isNull();
            assertThat(v.getRubricVersionId()).isEqualTo(saved.getRubricVersionId());
            assertThat(v.getStatus()).isEqualTo(RubricVersionStatus.PUBLISHED);
            assertThat(v.getChecksum()).isEqualTo("abc");
            assertThat(v.getDimensionsJson()).isEqualTo("[\"CONFORMANCE\"]");
            assertThat(v.getApplicableContextJson()).isEqualTo("[]");
            assertThat(v.getScoringPolicyJson()).isEqualTo("{}");
            assertThat(v.getTitle()).isEqualTo("Version title");
            assertThat(v.getOwner()).isEqualTo("Version owner");
            assertThat(v.getCreatedBy()).isEqualTo("creator");
            assertThat(v.getPublishedBy()).isEqualTo("publisher");
            assertThat(v.getCreatedAt()).isNotNull();
            assertThat(v.getUpdatedAt()).isNotNull();
        }
        assertThat(reads.get(0)).hasSize(2);
        assertThat(reads.get(1)).hasSize(1);
    }

    @Test
    @DisplayName("no filters -> every rubric")
    void search_any() {
        persistThreeRubrics();

        assertThat(search(RubricSearch.ANY)).containsExactly("bare-minimum-requirements", "cross-measure-patient", "old_100%");
    }

    @Test
    @DisplayName("text is found in the id, the title or the owner, whatever its case")
    void search_text() {
        persistThreeRubrics();

        assertThat(search(new RubricSearch(null, "MINIMUM", null))).containsExactly("bare-minimum-requirements"); // id and title
        assertThat(search(new RubricSearch(null, "cross-measure pat", null))).containsExactly("cross-measure-patient"); // title only
        assertThat(search(new RubricSearch(null, "lantana", null))).containsExactly("cross-measure-patient"); // owner
        assertThat(search(new RubricSearch(null, "measure", null))).containsExactly("cross-measure-patient");
        assertThat(search(new RubricSearch(null, "nothing-like-this", null))).isEmpty();
    }

    @Test
    @DisplayName("% and _ in the text are characters to find, not wildcards")
    void search_textIsNotAPattern() {
        persistThreeRubrics();

        assertThat(search(new RubricSearch(null, "100%", null))).containsExactly("old_100%");
        assertThat(search(new RubricSearch(null, "d_1", null))).containsExactly("old_100%");
        // as wildcards these would match every rubric
        assertThat(search(new RubricSearch(null, "%", null))).containsExactly("old_100%");
        assertThat(search(new RubricSearch(null, "_", null))).containsExactly("old_100%");
    }

    @Test
    @DisplayName("owner is an exact match, and a rubric without an owner never matches one")
    void search_owner() {
        persistThreeRubrics();

        assertThat(search(new RubricSearch(null, null, "lcg"))).containsExactly("bare-minimum-requirements");
        assertThat(search(new RubricSearch(null, null, "lc"))).isEmpty();
    }

    @Test
    @DisplayName("status keeps the rubrics with a version in that status")
    void search_status() {
        persistThreeRubrics();

        assertThat(search(new RubricSearch(RubricVersionStatus.DRAFT, null, null)))
                .containsExactly("bare-minimum-requirements", "cross-measure-patient");
        assertThat(search(new RubricSearch(RubricVersionStatus.RETIRED, null, null))).containsExactly("old_100%");
    }

    @Test
    @DisplayName("the filters combine: all of them must hold")
    void search_combined() {
        persistThreeRubrics();

        assertThat(search(new RubricSearch(RubricVersionStatus.DRAFT, "measure", "Lantana"))).containsExactly("cross-measure-patient");
        assertThat(search(new RubricSearch(RubricVersionStatus.PUBLISHED, "measure", null))).isEmpty();
    }

    @Test
    @DisplayName("a rubric with several versions in the status is returned once, and the total counts rubrics")
    void search_countsRubricsNotVersions() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistVersion("piqi.core", "1.1.0", RubricVersionStatus.PUBLISHED);
        persistVersion("piqi.core", "1.2.0", RubricVersionStatus.PUBLISHED);
        entityManager.clear();

        Page<Rubric> page = rubricRepository.findAll(
                RubricSpecifications.matching(new RubricSearch(RubricVersionStatus.PUBLISHED, null, null)), PageRequest.of(0, 10));

        assertThat(page.getContent()).hasSize(1);
        assertThat(page.getTotalElements()).isEqualTo(1);
    }

    @Test
    @DisplayName("the search pages and sorts")
    void search_pagesAndSorts() {
        persistThreeRubrics();

        Page<Rubric> second = rubricRepository.findAll(RubricSpecifications.matching(RubricSearch.ANY),
                PageRequest.of(1, 2, Sort.by(Sort.Order.desc("title"), Sort.Order.asc("rubricId"))));

        assertThat(second.getTotalElements()).isEqualTo(3);
        assertThat(second.getTotalPages()).isEqualTo(2);
        // titles descending: Retired thing, Cross-Measure Patient, ACH Monthly...
        assertThat(second.getContent()).extracting(Rubric::getRubricId).containsExactly("bare-minimum-requirements");
    }

    // ------------------------------------------------------------------
    // $search: the versions listed, and the sort on their newest update
    // ------------------------------------------------------------------

    private static final OffsetDateTime T1 = OffsetDateTime.parse("2026-12-01T10:00:00Z");
    private static final OffsetDateTime T2 = OffsetDateTime.parse("2026-12-02T10:00:00Z");
    private static final OffsetDateTime T3 = OffsetDateTime.parse("2026-12-03T10:00:00Z");

    private void persistVersion(String rubricId, String semver, RubricVersionStatus status, String title, String owner,
                                String dimensionsJson, OffsetDateTime updatedAt) {
        RubricVersion version = entityManager.persistAndFlush(RubricVersion.builder()
                .rubricId(rubricId).semver(semver).status(status).checksum("checksum-" + semver)
                .title(title).owner(owner).dimensionsJson(dimensionsJson).build());
        // creation sets updatedAt to now; move it to the time the test needs
        version.setUpdatedAt(updatedAt);
        entityManager.flush();
    }

    /**
     * The example in the API contract: vitals-check is owned by Team A, its 1.0.0 is PUBLISHED and owned by Team A,
     * its 2.0.0 is a DRAFT owned by Team B. labs has one PUBLISHED version updated between the two.
     */
    private void persistVitalsAndLabs() {
        persistRubric("vitals-check", "Vitals Check", "Team A");
        persistVersion("vitals-check", "1.0.0", RubricVersionStatus.PUBLISHED, "Vitals Check", "Team A",
                "[\"CONFORMANCE\"]", T1);
        persistVersion("vitals-check", "2.0.0", RubricVersionStatus.DRAFT, "Vitals Check v2", "Team B",
                "[\"TERMINOLOGY\"]", T3);
        persistRubric("labs", "Labs", "Team C");
        persistVersion("labs", "1.0.0", RubricVersionStatus.PUBLISHED, "Labs", "Team C",
                "[\"COMPLETENESS\",\"CONFORMANCE\"]", T2);
        entityManager.clear();
    }

    // a $search (E3) search: the rubric's owner and titles are not searched
    private static RubricSearch search(Set<RubricVersionStatus> statuses, Set<PiqiDimension> dimensions, String text) {
        return new RubricSearch(statuses, dimensions, text, null, Set.of(), false, false);
    }

    @Test
    @DisplayName("GET /rubrics search still looks in the rubric's owner and the titles")
    void wideTextSearchKeepsRubricOwnerAndTitles() {
        persistVitalsAndLabs();

        RubricSearch byRubricOwner = new RubricSearch(Set.of(), Set.of(), "Team A", null);
        assertThat(listedSemvers("vitals-check", byRubricOwner)).containsExactly("1.0.0", "2.0.0");
        RubricSearch byTitle = new RubricSearch(Set.of(), Set.of(), "Vitals Check v2", null);
        assertThat(listedSemvers("vitals-check", byTitle)).containsExactly("2.0.0");
    }

    // a $search (E3) search on the versions' own owners only
    private static RubricSearch byOwner(Set<String> owners, boolean noOwner) {
        return new RubricSearch(Set.of(), Set.of(), null, null, owners, noOwner, false);
    }

    private List<String> listedSemvers(String rubricId, RubricSearch search) {
        // the projection the search runs, so these tests also prove its subqueries work through it
        return versionRepository.findSummaries(RubricSpecifications.listedVersionsOf(List.of(rubricId), search)).stream()
                .map(RubricVersion::getSemver).sorted().toList();
    }

    @Test
    @DisplayName("$search: status and dimension apply to the same version")
    void searchFiltersApplyToTheSameVersion() {
        persistVitalsAndLabs();

        // vitals-check's TERMINOLOGY version is a DRAFT, not PUBLISHED
        assertThat(search(search(Set.of(RubricVersionStatus.PUBLISHED), Set.of(PiqiDimension.TERMINOLOGY), null))).isEmpty();
        assertThat(search(search(Set.of(RubricVersionStatus.PUBLISHED), Set.of(PiqiDimension.CONFORMANCE), null)))
                .containsExactly("labs", "vitals-check");
        // values inside one filter are "any of"
        assertThat(search(search(Set.of(), Set.of(PiqiDimension.TERMINOLOGY, PiqiDimension.COMPLETENESS), null)))
                .containsExactly("labs", "vitals-check");
        assertThat(search(search(Set.of(RubricVersionStatus.RETIRED, RubricVersionStatus.DRAFT), Set.of(), null)))
                .containsExactly("vitals-check");

        assertThat(listedSemvers("vitals-check", search(Set.of(), Set.of(PiqiDimension.CONFORMANCE), null)))
                .containsExactly("1.0.0");
        assertThat(listedSemvers("vitals-check", RubricSearch.ANY)).containsExactly("1.0.0", "2.0.0");
    }

    @Test
    @DisplayName("$search: text in the rubric id lists all its kept versions, text only in some versions' owners lists only those")
    void searchPicksVersions() {
        persistVitalsAndLabs();

        // only 2.0.0 is owned by Team B
        assertThat(search(search(Set.of(), Set.of(), "team b"))).containsExactly("vitals-check");
        assertThat(listedSemvers("vitals-check", search(Set.of(), Set.of(), "team b"))).containsExactly("2.0.0");

        // the rubric's owner (Team A) is not searched: only the version Team A owns is listed
        assertThat(listedSemvers("vitals-check", search(Set.of(), Set.of(), "Team A"))).containsExactly("1.0.0");
        assertThat(listedSemvers("vitals-check", search(Set.of(RubricVersionStatus.DRAFT), Set.of(), "Team A")))
                .isEmpty();
        // the rubric id matches: every version is listed
        assertThat(listedSemvers("vitals-check", search(Set.of(), Set.of(), "vitals-check"))).containsExactly("1.0.0", "2.0.0");
        // ... but still only the versions the other filters kept
        assertThat(listedSemvers("vitals-check", search(Set.of(RubricVersionStatus.DRAFT), Set.of(), "vitals")))
                .containsExactly("2.0.0");
        // titles are not searched
        assertThat(search(search(Set.of(), Set.of(), "Vitals Check v2"))).isEmpty();

        // a match in a version the status removed does not count
        assertThat(search(search(Set.of(RubricVersionStatus.PUBLISHED), Set.of(), "team b"))).isEmpty();
        assertThat(listedSemvers("vitals-check", search(Set.of(RubricVersionStatus.PUBLISHED), Set.of(), "team b")))
                .isEmpty();
    }

    @Test
    @DisplayName("the GET list's search also finds a version's own owner")
    void searchFindsAVersionsOwnOwnerForTheGetList() {
        persistVitalsAndLabs();

        assertThat(search(new RubricSearch(null, "team b", null))).containsExactly("vitals-check");
        assertThat(search(new RubricSearch(RubricVersionStatus.PUBLISHED, "team b", null))).isEmpty();
    }

    @Test
    @DisplayName("$search does not search titles: not the rubric's, not a version's own")
    void searchLeavesOutTitles() {
        persistVitalsAndLabs();

        // "Vitals Check" is the rubric's title and 1.0.0's; "v2" is only in 2.0.0's title
        assertThat(search(search(Set.of(), Set.of(), "Vitals Check"))).isEmpty();
        assertThat(search(search(Set.of(), Set.of(), "v2"))).isEmpty();
        assertThat(listedSemvers("vitals-check", search(Set.of(), Set.of(), "v2"))).isEmpty();
        // the id and owners are still searched
        assertThat(search(search(Set.of(), Set.of(), "vitals-"))).containsExactly("vitals-check");
        assertThat(search(search(Set.of(), Set.of(), "team c"))).containsExactly("labs");
    }

    @Test
    @DisplayName("the GET list's search still finds titles, the rubric's and a version's own")
    void getListStillSearchesTitles() {
        persistVitalsAndLabs();

        assertThat(search(new RubricSearch(null, "Vitals Check", null))).containsExactly("vitals-check");
        assertThat(search(new RubricSearch(null, "v2", null))).containsExactly("vitals-check");
        assertThat(listedSemvers("vitals-check", new RubricSearch(null, "v2", null))).containsExactly("2.0.0");
    }

    @Test
    @DisplayName("$search owner: versions whose own owner is any of those asked for, exactly with case ignored")
    void searchByVersionOwner() {
        persistVitalsAndLabs();

        // only vitals-check's 2.0.0 is owned by Team B, though the rubric's owner is Team A
        assertThat(search(byOwner(Set.of("Team B"), false))).containsExactly("vitals-check");
        assertThat(listedSemvers("vitals-check", byOwner(Set.of("TEAM B"), false))).containsExactly("2.0.0");
        // any of several
        assertThat(search(byOwner(Set.of("team a", "Team C"), false))).containsExactly("labs", "vitals-check");
        assertThat(listedSemvers("vitals-check", byOwner(Set.of("team a", "Team C"), false))).containsExactly("1.0.0");
        // exact, not "contains"
        assertThat(search(byOwner(Set.of("Team"), false))).isEmpty();
        assertThat(search(byOwner(Set.of("Team B2"), false))).isEmpty();
        // on the same version as the other filters: 2.0.0 is the Team B version, and it is a DRAFT
        assertThat(search(new RubricSearch(Set.of(RubricVersionStatus.PUBLISHED), Set.of(), null, null,
                Set.of("Team B"), false, false))).isEmpty();
        assertThat(search(new RubricSearch(Set.of(), Set.of(), "vitals", null, Set.of("Team B"), false, false)))
                .containsExactly("vitals-check");
    }

    @Test
    @DisplayName("$search noOwner: versions without an owner; with owners, those too")
    void searchByNoOwner() {
        persistVitalsAndLabs();
        persistRubric("orphan", "Orphan", null);
        persistVersion("orphan", "1.0.0", RubricVersionStatus.DRAFT, "Orphan", null, "[\"CONFORMANCE\"]", T1);
        // a blank owner saved before owners were cleaned counts as none
        persistVersion("vitals-check", "3.0.0", RubricVersionStatus.DRAFT, "Vitals v3", "  ", "[\"CONFORMANCE\"]", T2);
        entityManager.clear();

        assertThat(search(byOwner(Set.of(), true))).containsExactly("orphan", "vitals-check");
        assertThat(listedSemvers("vitals-check", byOwner(Set.of(), true))).containsExactly("3.0.0");
        assertThat(search(byOwner(Set.of("Team C"), true))).containsExactly("labs", "orphan", "vitals-check");
        assertThat(listedSemvers("vitals-check", byOwner(Set.of("Team B"), true))).containsExactly("2.0.0", "3.0.0");
        // false is no filter at all
        assertThat(search(byOwner(Set.of(), false))).containsExactly("labs", "orphan", "vitals-check");
    }

    @Test
    @DisplayName("the owners of live versions, each once as stored; soft deleted versions and no owner left out")
    void findDistinctLiveVersionOwners() {
        persistVitalsAndLabs();
        persistVersion("labs", "2.0.0", RubricVersionStatus.DRAFT, "Labs 2", "Team C", "[\"CONFORMANCE\"]", T3);
        persistVersion("labs", "3.0.0", RubricVersionStatus.DRAFT, "Labs 3", null, "[\"CONFORMANCE\"]", T3);
        persistVersion("labs", "4.0.0", RubricVersionStatus.DRAFT, "Labs 4", "Gone team", "[\"CONFORMANCE\"]", T3);
        RubricVersion gone = versionRepository.findByRubricIdAndSemverAndDeletedFalse("labs", "4.0.0").orElseThrow();
        assertThat(versionRepository.softDeleteIfStatus(gone.getRubricVersionId(), RubricVersionStatus.DRAFT, null,
                T3, "deleter")).isEqualTo(1);
        entityManager.clear();

        assertThat(versionRepository.findDistinctLiveVersionOwners())
                .containsExactlyInAnyOrder("Team A", "Team B", "Team C");
    }

    @Test
    @DisplayName("$search sorts on the newest update among the listed versions, then the id, and still counts")
    void searchSortsOnTheNewestListedVersionUpdate() {
        persistVitalsAndLabs();

        // vitals-check's newest version (T3) is newer than labs (T2)
        assertThat(sortedByUpdate(RubricSearch.ANY, Sort.Direction.DESC)).containsExactly("vitals-check", "labs");
        assertThat(sortedByUpdate(RubricSearch.ANY, Sort.Direction.ASC)).containsExactly("labs", "vitals-check");
        // with only PUBLISHED listed, vitals-check's newest is 1.0.0 (T1), older than labs
        assertThat(sortedByUpdate(search(Set.of(RubricVersionStatus.PUBLISHED), Set.of(), null), Sort.Direction.DESC))
                .containsExactly("labs", "vitals-check");

        // a page smaller than the result makes Spring run the count query, which must not carry the order
        Page<Rubric> first = rubricRepository.findAll(RubricSpecifications.matching(RubricSearch.ANY)
                        .and(RubricSpecifications.orderedByLatestListedVersionUpdate(RubricSearch.ANY, Sort.Direction.DESC)),
                PageRequest.of(0, 1));
        assertThat(first.getTotalElements()).isEqualTo(2);
        assertThat(first.getContent()).extracting(Rubric::getRubricId).containsExactly("vitals-check");
    }

    private List<String> sortedByUpdate(RubricSearch search, Sort.Direction direction) {
        return rubricRepository.findAll(RubricSpecifications.matching(search)
                                .and(RubricSpecifications.orderedByLatestListedVersionUpdate(search, direction)),
                        PageRequest.of(0, 10))
                .map(Rubric::getRubricId).getContent();
    }

    @Test
    @DisplayName("owners are distinct, in order, without the rubrics that have none")
    void findDistinctOwners() {
        persistThreeRubrics();
        persistRubric("another", "Another", "lcg");
        persistRubric("blank-owner", "Blank owner", "");
        entityManager.clear();

        assertThat(rubricRepository.findDistinctOwners()).containsExactly("Lantana", "lcg");
    }

    @Test
    @DisplayName("owners leave out the rubrics without a live version: no versions, or only soft deleted ones")
    void findDistinctOwners_onlyRubricsWithALiveVersion() {
        persistRubric("live-rubric", "Live", "live-owner");
        persistVersion("live-rubric", "1.0.0", RubricVersionStatus.DRAFT);
        persistSoftDeleted("live-rubric", "2.0.0");
        persistRubric("gone-rubric", "Gone", "gone-owner");
        persistSoftDeleted("gone-rubric", "1.0.0");
        persistRubric("empty-rubric", "Empty", "empty-owner");
        entityManager.clear();

        assertThat(rubricRepository.findDistinctOwners()).containsExactly("live-owner");
    }

    @Test
    @DisplayName("the live version saved most recently: the latest updatedAt, never a soft deleted one")
    void latestLiveVersion() {
        persistVitalsAndLabs();
        assertThat(versionRepository.findFirstByRubricIdAndDeletedFalseOrderByUpdatedAtDescRubricVersionIdDesc(
                "vitals-check")).get().extracting(RubricVersion::getSemver).isEqualTo("2.0.0");

        RubricVersion newest = versionRepository.findByRubricIdAndSemverAndDeletedFalse("vitals-check", "2.0.0")
                .orElseThrow();
        versionRepository.softDeleteIfStatus(newest.getRubricVersionId(), RubricVersionStatus.DRAFT, null, T3, "deleter");

        assertThat(versionRepository.findFirstByRubricIdAndDeletedFalseOrderByUpdatedAtDescRubricVersionIdDesc(
                "vitals-check")).get().extracting(RubricVersion::getSemver).isEqualTo("1.0.0");
        assertThat(versionRepository.findFirstByRubricIdAndDeletedFalseOrderByUpdatedAtDescRubricVersionIdDesc(
                "no-such-rubric")).isEmpty();
    }

    @Test
    @DisplayName("the live version saved most recently: on a tie of updatedAt, the newest row")
    void latestLiveVersion_tieGoesToTheNewestRow() {
        persistRubric("tied", "Tied", "qa");
        persistVersion("tied", "1.0.0", RubricVersionStatus.DRAFT, "First", "qa", "[\"CONFORMANCE\"]", T1);
        persistVersion("tied", "2.0.0", RubricVersionStatus.DRAFT, "Second", "qa", "[\"CONFORMANCE\"]", T1);
        entityManager.clear();

        assertThat(versionRepository.findFirstByRubricIdAndDeletedFalseOrderByUpdatedAtDescRubricVersionIdDesc("tied"))
                .get().extracting(RubricVersion::getSemver).isEqualTo("2.0.0");
    }

    @Test
    @DisplayName("updateTitleOwnerAndUpdatedAt sets the values given, updatedAt included, and leaves createdAt")
    void updateTitleOwnerAndUpdatedAt() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        persistRubric("other", "Other", "qa");
        OffsetDateTime createdAt = rubricRepository.findById("piqi.core").orElseThrow().getCreatedAt();
        entityManager.clear();

        assertThat(rubricRepository.updateTitleOwnerAndUpdatedAt("piqi.core", "Older", null, T1)).isEqualTo(1);

        Rubric updated = rubricRepository.findById("piqi.core").orElseThrow();
        assertThat(updated.getTitle()).isEqualTo("Older");
        assertThat(updated.getOwner()).isNull();
        assertThat(updated.getUpdatedAt()).isAtSameInstantAs(T1);
        assertThat(updated.getCreatedAt()).isAtSameInstantAs(createdAt);
        assertThat(rubricRepository.findById("other").orElseThrow().getTitle()).isEqualTo("Other");
    }

    // ------------------------------------------------------------------
    // Check counts
    // ------------------------------------------------------------------

    @Test
    @DisplayName("counts a version's live checks; replaced checks and versions that were not asked about are left out")
    void countLiveByRubricVersionIdIn() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion first = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        RubricVersion second = persistVersion("piqi.core", "1.1.0", RubricVersionStatus.DRAFT);
        RubricVersion empty = persistVersion("piqi.core", "1.2.0", RubricVersionStatus.DRAFT);
        RubricVersion notAsked = persistVersion("piqi.core", "2.0.0", RubricVersionStatus.DRAFT);
        persistCheck(first.getRubricVersionId(), "a", false);
        persistCheck(first.getRubricVersionId(), "b", false);
        persistCheck(first.getRubricVersionId(), "replaced", true);
        persistCheck(second.getRubricVersionId(), "a", false);
        persistCheck(notAsked.getRubricVersionId(), "a", false);
        entityManager.clear();

        Map<Long, Long> counts = new HashMap<>();
        for (Object[] row : checkRepository.countLiveByRubricVersionIdIn(
                List.of(first.getRubricVersionId(), second.getRubricVersionId(), empty.getRubricVersionId()))) {
            counts.put((Long) row[0], ((Number) row[1]).longValue());
        }

        assertThat(counts).containsOnly(
                Map.entry(first.getRubricVersionId(), 2L),
                Map.entry(second.getRubricVersionId(), 1L));
    }

    // ------------------------------------------------------------------
    // Deleting a draft
    // ------------------------------------------------------------------

    @Test
    @DisplayName("deleteByRubricVersionId removes a version's checks, the replaced ones too, and no other version's")
    void deleteByRubricVersionId() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion draft = persistVersion("piqi.core", "1.1.0", RubricVersionStatus.DRAFT);
        RubricVersion other = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistCheck(draft.getRubricVersionId(), "a", false);
        persistCheck(draft.getRubricVersionId(), "replaced", true);
        persistCheck(other.getRubricVersionId(), "a", false);

        int deleted = checkRepository.deleteByRubricVersionId(draft.getRubricVersionId());

        assertThat(deleted).isEqualTo(2);
        assertThat(checkRepository.findAll()).extracting(RubricCheck::getRubricVersionId)
                .containsExactly(other.getRubricVersionId());
    }

    @Test
    @DisplayName("deleteIfStatus deletes a version in the expected status")
    void deleteIfStatus_deletes() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion draft = persistVersion("piqi.core", "1.1.0", RubricVersionStatus.DRAFT);

        assertThat(versionRepository.deleteIfStatus(draft.getRubricVersionId(), RubricVersionStatus.DRAFT)).isEqualTo(1);
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.1.0")).isEmpty();
        assertThat(versionRepository.countByRubricId("piqi.core")).isZero();
    }

    @Test
    @DisplayName("deleteIfStatus leaves a version in another status alone")
    void deleteIfStatus_guards() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion published = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        assertThat(versionRepository.deleteIfStatus(published.getRubricVersionId(), RubricVersionStatus.DRAFT)).isZero();
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0")).isPresent();
        assertThat(versionRepository.countByRubricId("piqi.core")).isEqualTo(1);
    }

    @Test
    @DisplayName("deleteIfStatusAndChecksum deletes a draft only while it holds the checksum given")
    void deleteIfStatusAndChecksum_guardsTheChecksum() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion draft = persistVersion("piqi.core", "1.1.0", RubricVersionStatus.DRAFT);

        assertThat(versionRepository.deleteIfStatusAndChecksum(
                draft.getRubricVersionId(), RubricVersionStatus.DRAFT, "saved-since")).isZero();
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.1.0")).isPresent();

        assertThat(versionRepository.deleteIfStatusAndChecksum(
                draft.getRubricVersionId(), RubricVersionStatus.DRAFT, "checksum-1.1.0")).isEqualTo(1);
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.1.0")).isEmpty();
    }

    // ---- soft delete ----------------------------------------------------------------------------------------------

    private RubricVersion persistSoftDeleted(String rubricId, String semver) {
        RubricVersion version = persistVersion(rubricId, semver, RubricVersionStatus.DRAFT);
        assertThat(versionRepository.softDeleteIfStatus(version.getRubricVersionId(), RubricVersionStatus.DRAFT, null,
                OffsetDateTime.parse("2026-12-01T10:00:00Z"), "deleter")).isEqualTo(1);
        entityManager.clear();
        return version;
    }

    @Test
    @DisplayName("softDeleteIfStatus marks a live draft deleted, with when and who, exactly once")
    void softDeleteIfStatus_marksOnce() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion draft = persistVersion("piqi.core", "1.1.0", RubricVersionStatus.DRAFT);
        OffsetDateTime at = OffsetDateTime.parse("2026-12-01T10:00:00Z");

        assertThat(versionRepository.softDeleteIfStatus(draft.getRubricVersionId(), RubricVersionStatus.DRAFT, null,
                at, "deleter")).isEqualTo(1);
        assertThat(versionRepository.softDeleteIfStatus(draft.getRubricVersionId(), RubricVersionStatus.DRAFT, null,
                at.plusHours(1), "again")).isZero();

        RubricVersion row = versionRepository.findById(draft.getRubricVersionId()).orElseThrow();
        assertThat(row.isDeleted()).isTrue();
        assertThat(row.getDeletedAt().toInstant()).isEqualTo(at.toInstant());
        assertThat(row.getDeletedBy()).isEqualTo("deleter");
        assertThat(row.getStatus()).isEqualTo(RubricVersionStatus.DRAFT);
    }

    @Test
    @DisplayName("softDeleteIfStatus leaves a version in another status alone")
    void softDeleteIfStatus_guardsTheStatus() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion published = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);

        assertThat(versionRepository.softDeleteIfStatus(published.getRubricVersionId(), RubricVersionStatus.DRAFT,
                null, OffsetDateTime.now(), "deleter")).isZero();
        assertThat(versionRepository.findById(published.getRubricVersionId()).orElseThrow().isDeleted()).isFalse();
    }

    @Test
    @DisplayName("softDeleteIfStatus with a checksum marks a draft only while it holds that checksum")
    void softDeleteIfStatus_guardsTheChecksum() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion draft = persistVersion("piqi.core", "1.1.0", RubricVersionStatus.DRAFT);

        assertThat(versionRepository.softDeleteIfStatus(draft.getRubricVersionId(), RubricVersionStatus.DRAFT,
                "saved-since", OffsetDateTime.now(), "deleter")).isZero();
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.1.0")).isPresent();

        assertThat(versionRepository.softDeleteIfStatus(draft.getRubricVersionId(), RubricVersionStatus.DRAFT,
                "checksum-1.1.0", OffsetDateTime.now(), "deleter")).isEqualTo(1);
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.1.0")).isEmpty();
    }

    @Test
    @DisplayName("a soft deleted draft is not published, retired or replaced by a guarded update")
    void guardedUpdatesSkipASoftDeletedDraft() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion deleted = persistSoftDeleted("piqi.core", "1.1.0");
        Long id = deleted.getRubricVersionId();

        assertThat(versionRepository.publishIfStatus(id, RubricVersionStatus.DRAFT, "checksum-1.1.0",
                RubricVersionStatus.PUBLISHED, OffsetDateTime.now(), "publisher")).isZero();
        assertThat(versionRepository.retireIfPublished(id, RubricVersionStatus.PUBLISHED, RubricVersionStatus.RETIRED,
                OffsetDateTime.now(), "retirer")).isZero();
        assertThat(versionRepository.replaceDraftIfUnchanged(id, RubricVersionStatus.DRAFT, null, "new", "{}", null,
                null, null, "t", "o", OffsetDateTime.now(), "saver")).isZero();

        RubricVersion row = versionRepository.findById(id).orElseThrow();
        assertThat(row.getStatus()).isEqualTo(RubricVersionStatus.DRAFT);
        assertThat(row.getChecksum()).isEqualTo("checksum-1.1.0");
    }

    @Test
    @DisplayName("a soft deleted semver can be stored again, as a second row beside the soft deleted one")
    void aSoftDeletedSemverCanBeStoredAgain() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        RubricVersion deleted = persistSoftDeleted("piqi.core", "1.0.0");

        RubricVersion again = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        entityManager.clear();

        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.0.0"))
                .get().extracting(RubricVersion::getRubricVersionId).isEqualTo(again.getRubricVersionId());
        assertThat(versionRepository.findById(deleted.getRubricVersionId()).orElseThrow().isDeleted()).isTrue();
    }

    @Test
    @DisplayName("every version read skips soft deleted versions; countByRubricId counts every row")
    void versionReadsSkipSoftDeleted() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        persistVersion("piqi.core", "1.2.0", RubricVersionStatus.DRAFT);
        persistSoftDeleted("piqi.core", "1.1.0");

        assertThat(versionRepository.findByRubricIdAndDeletedFalse("piqi.core"))
                .extracting(RubricVersion::getSemver).containsExactlyInAnyOrder("1.0.0", "1.2.0");
        assertThat(versionRepository.findByRubricIdAndStatusAndDeletedFalse("piqi.core", RubricVersionStatus.DRAFT))
                .extracting(RubricVersion::getSemver).containsExactly("1.2.0");
        assertThat(versionRepository.findByRubricIdInAndDeletedFalse(List.of("piqi.core")))
                .extracting(RubricVersion::getSemver).containsExactlyInAnyOrder("1.0.0", "1.2.0");
        assertThat(versionRepository.findByRubricIdInAndStatusAndDeletedFalse(List.of("piqi.core"),
                RubricVersionStatus.DRAFT)).extracting(RubricVersion::getSemver).containsExactly("1.2.0");
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse("piqi.core", "1.1.0")).isEmpty();
        assertThat(versionRepository.findSummariesByRubricId("piqi.core"))
                .extracting(RubricVersion::getSemver).containsExactlyInAnyOrder("1.0.0", "1.2.0");
        assertThat(versionRepository.findSummariesByRubricIdAndStatus("piqi.core", RubricVersionStatus.DRAFT))
                .extracting(RubricVersion::getSemver).containsExactly("1.2.0");
        assertThat(versionRepository.findSummariesByRubricIdIn(List.of("piqi.core")))
                .extracting(RubricVersion::getSemver).containsExactlyInAnyOrder("1.0.0", "1.2.0");
        assertThat(versionRepository.findSummariesByRubricIdInAndStatus(List.of("piqi.core"),
                RubricVersionStatus.DRAFT)).extracting(RubricVersion::getSemver).containsExactly("1.2.0");
        assertThat(versionRepository.findSummaries(RubricSpecifications.listedVersionsOf(List.of("piqi.core"),
                RubricSearch.ANY))).extracting(RubricVersion::getSemver).containsExactlyInAnyOrder("1.0.0", "1.2.0");
        assertThat(versionRepository.findKeysByRubricId("piqi.core"))
                .extracting(k -> k.semver()).containsExactlyInAnyOrder("1.0.0", "1.2.0");
        assertThat(versionRepository.findRefsByRubricIdIn(List.of("piqi.core")))
                .extracting(r -> r.semver()).containsExactlyInAnyOrder("1.0.0", "1.2.0");
        Map<Object, Long> counts = new HashMap<>();
        versionRepository.countGroupedByStatus().forEach(row -> counts.put(row[0], ((Number) row[1]).longValue()));
        assertThat(counts).containsEntry(RubricVersionStatus.DRAFT, 1L).containsEntry(RubricVersionStatus.PUBLISHED, 1L);
        // the soft deleted row still refers to the rubric
        assertThat(versionRepository.countByRubricId("piqi.core")).isEqualTo(3);
    }

    @Test
    @DisplayName("a rubric whose versions are all soft deleted keeps its row but is not found by the rubric reads")
    void rubricReadsSkipARubricWithOnlySoftDeletedVersions() {
        persistRubric("gone-rubric", "Gone", "qa");
        persistSoftDeleted("gone-rubric", "1.0.0");
        persistRubric("live-rubric", "Live", "qa");
        persistVersion("live-rubric", "1.0.0", RubricVersionStatus.DRAFT);
        persistSoftDeleted("live-rubric", "2.0.0");
        entityManager.clear();

        assertThat(rubricRepository.findById("gone-rubric")).isPresent();
        assertThat(rubricRepository.existsWithLiveVersionById("gone-rubric")).isFalse();
        assertThat(rubricRepository.existsWithLiveVersionById("live-rubric")).isTrue();
        assertThat(rubricRepository.existsWithLiveVersionById("no-such-rubric")).isFalse();
        assertThat(rubricRepository.findWithLiveVersionById("gone-rubric")).isEmpty();
        assertThat(rubricRepository.findWithLiveVersionById("live-rubric")).isPresent();
        assertThat(rubricRepository.findWithLiveVersion(PageRequest.of(0, 10)))
                .extracting(Rubric::getRubricId).containsExactly("live-rubric");
        assertThat(rubricRepository.findByVersionStatus(RubricVersionStatus.DRAFT, PageRequest.of(0, 10)))
                .extracting(Rubric::getRubricId).containsExactly("live-rubric");
        assertThat(rubricRepository.findIdsLike("%rubric%", PageRequest.of(0, 10)).getContent())
                .containsExactly("live-rubric");
        assertThat(search(RubricSearch.ANY)).containsExactly("live-rubric");
    }

    @Test
    @DisplayName("a draft with checks, and then its rubric with its history, can be deleted in that order")
    void deletingTheLastDraftAndItsRubric() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        persistRubric("other", "Other", "qa");
        RubricVersion draft = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
        persistCheck(draft.getRubricVersionId(), "a", false);
        persistEvent("piqi.core", RubricLifecycleAction.REGISTERED);
        persistEvent("other", RubricLifecycleAction.REGISTERED);

        // the order RubricLifecycleService.deleteDraft uses; any other violates a foreign key
        checkRepository.deleteByRubricVersionId(draft.getRubricVersionId());
        versionRepository.deleteIfStatus(draft.getRubricVersionId(), RubricVersionStatus.DRAFT);
        assertThat(lifecycleEventRepository.deleteByRubricId("piqi.core")).isEqualTo(1);
        rubricRepository.deleteById("piqi.core");
        rubricRepository.flush();
        entityManager.clear();

        assertThat(rubricRepository.findById("piqi.core")).isEmpty();
        assertThat(rubricRepository.findById("other")).isPresent();
        assertThat(lifecycleEventRepository.findByRubricIdOrderByOccurredAtDesc("other")).hasSize(1);
    }

    @Test
    @DisplayName("a DELETED event can be stored and read back")
    void deletedEventRoundTrips() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        persistEvent("piqi.core", RubricLifecycleAction.DELETED);
        entityManager.clear();

        assertThat(lifecycleEventRepository.findByRubricIdOrderByOccurredAtDesc("piqi.core"))
                .extracting(RubricLifecycleEvent::getAction).containsExactly(RubricLifecycleAction.DELETED);
    }

    @Test
    @DisplayName("counting the other published versions leaves out the version named and other statuses and rubrics")
    void countOtherPublished() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        persistRubric("other", "Other", "qa");
        RubricVersion first = persistVersion("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
        RubricVersion second = persistVersion("piqi.core", "1.1.0", RubricVersionStatus.PUBLISHED);
        persistVersion("piqi.core", "1.2.0", RubricVersionStatus.DRAFT);
        persistVersion("piqi.core", "0.9.0", RubricVersionStatus.RETIRED);
        persistVersion("other", "1.0.0", RubricVersionStatus.PUBLISHED);

        assertThat(versionRepository.countByRubricIdAndStatusAndRubricVersionIdNot(
                "piqi.core", RubricVersionStatus.PUBLISHED, first.getRubricVersionId())).isEqualTo(1);

        versionRepository.retireIfPublished(second.getRubricVersionId(), RubricVersionStatus.PUBLISHED,
                RubricVersionStatus.RETIRED, java.time.OffsetDateTime.now(), "qa");
        assertThat(versionRepository.countByRubricIdAndStatusAndRubricVersionIdNot(
                "piqi.core", RubricVersionStatus.PUBLISHED, first.getRubricVersionId())).isZero();
    }

    @Test
    @DisplayName("locking a rubric returns its row, and nothing for an unknown id")
    void lockById() {
        persistRubric("piqi.core", "PIQI Core", "qa");
        entityManager.clear();

        assertThat(rubricRepository.lockById("piqi.core")).map(Rubric::getRubricId).contains("piqi.core");
        assertThat(rubricRepository.lockById("missing")).isEmpty();
    }
}
