package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.records.RubricSearch;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.MethodSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.context.annotation.Import;
import org.springframework.data.domain.PageRequest;
import org.springframework.http.HttpHeaders;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.request.MockHttpServletRequestBuilder;

import java.nio.charset.StandardCharsets;
import java.time.Instant;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.delete;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;

/**
 * {@code POST /rubrics/{rubricId}/versions/{semver}/$delete}, the soft delete, checked on the sample rubrics: what it
 * marks and records, that only a live DRAFT can be soft deleted, the If-Match precondition, that a soft deleted
 * version is hidden from every read, that a rubric whose versions are all soft deleted is hidden until a new version is
 * saved, and that the semver can be saved again, as often as it is soft deleted.
 * <p>
 * H2 has no filtered unique index, so the database rule that a semver is unique among live versions only
 * (uq_rv_rubric_semver_live) is not here: this checks what the code does. RubricRegistryServiceTest covers a save that
 * the database refuses.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricSoftDeleteVersionSampleDataTest extends RubricSampleDataTestBase {

    // ---- calls ------------------------------------------------------------------------------------------------

    private MvcResult softDeleteRaw(String rubricId, String semver, String actor, String ifMatch) throws Exception {
        MockHttpServletRequestBuilder req = post(BASE + "/" + rubricId + "/versions/" + semver + "/$delete")
                .principal(() -> actor);
        if (ifMatch != null) {
            req.header(HttpHeaders.IF_MATCH, ifMatch);
        }
        return mvc.perform(req).andReturn();
    }

    private void softDeleted(String rubricId, String semver, String actor) throws Exception {
        MvcResult r = softDeleteRaw(rubricId, semver, actor, null);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(204);
        assertThat(r.getResponse().getContentAsString()).isEmpty();
        em.flush();
        em.clear();
    }

    private JsonNode body(MvcResult r) throws Exception {
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
    }

    private JsonNode problem(MvcResult r, int status) throws Exception {
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(status);
        JsonNode p = body(r);
        assertThat(p.fieldNames()).toIterable().contains("type", "title", "status", "detail", "instance");
        assertThat(p.get("status").asInt()).isEqualTo(status);
        return p;
    }

    private JsonNode getOk(String path) throws Exception {
        MvcResult r = mvc.perform(get(BASE + path)).andReturn();
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        return body(r).get("data");
    }

    private int getStatus(String path) throws Exception {
        return mvc.perform(get(BASE + path)).andReturn().getResponse().getStatus();
    }

    private JsonNode searchRubricIds(String text) throws Exception {
        MvcResult r = mvc.perform(get(BASE + "/$search-rubric-ids").param("search", text).param("size", "100"))
                .andReturn();
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        return body(r).get("data").get("content");
    }

    private void saveSynthetic(String rubricId, String semver, String title) throws Exception {
        save(rubricId, json(synthetic(rubricId, semver, title, "owner", "CONFORMANCE")), MediaType.APPLICATION_JSON,
                "saver");
        em.flush();
        em.clear();
    }

    /** Every row under the rubric id and semver, soft deleted ones included, oldest first. */
    private List<RubricVersion> rows(String rubricId, String semver) {
        em.flush();
        em.clear();
        return versionRepository.findAll().stream()
                .filter(v -> v.getRubricId().equals(rubricId) && v.getSemver().equals(semver))
                .sorted(Comparator.comparing(RubricVersion::getRubricVersionId))
                .toList();
    }

    private List<RubricCheck> checksOf(Long rubricVersionId) {
        return checkRepository.findAll().stream().filter(c -> c.getRubricVersionId().equals(rubricVersionId)).toList();
    }

    private static List<String> semvers(JsonNode versions) {
        List<String> out = new ArrayList<>();
        versions.forEach(v -> out.add(v.get("semver").asText()));
        return out;
    }

    private static List<String> textValues(JsonNode array) {
        List<String> out = new ArrayList<>();
        array.forEach(v -> out.add(v.asText()));
        return out;
    }

    private static String semverOf(String id) {
        return SAMPLE_TREE.get(id).get("semver").asText();
    }

    /** The 14 samples that are still a single DRAFT after the seed. */
    static Stream<String> draftSampleIds() {
        return SAMPLE_IDS.stream().filter(id -> !id.equals(CONDITION) && !id.equals(ENCOUNTER) && !id.equals(VITALS));
    }

    // ---- what a soft delete does ----------------------------------------------------------------------------------

    @Test
    void theVersionKeepsItsRowMarkedDeletedWithWhenAndWho() throws Exception {
        RubricVersion before = rows(SEMVER_ORDER, "1.10.0").get(0);
        Instant start = Instant.now();

        softDeleted(SEMVER_ORDER, "1.10.0", "pat-deleter");

        List<RubricVersion> rows = rows(SEMVER_ORDER, "1.10.0");
        assertThat(rows).hasSize(1);
        RubricVersion after = rows.get(0);
        assertThat(after.getRubricVersionId()).isEqualTo(before.getRubricVersionId());
        assertThat(after.isDeleted()).isTrue();
        assertThat(after.getDeletedBy()).isEqualTo("pat-deleter");
        assertThat(after.getDeletedAt().toInstant()).isAfterOrEqualTo(start.minusSeconds(1));
        // nothing else about the version changes
        assertThat(after.getStatus()).isEqualTo(before.getStatus());
        assertThat(after.getChecksum()).isEqualTo(before.getChecksum());
        assertThat(after.getDefinitionJson()).isEqualTo(before.getDefinitionJson());
        assertThat(after.getUpdatedAt().toInstant()).isEqualTo(before.getUpdatedAt().toInstant());
        assertThat(after.getUpdatedBy()).isEqualTo(before.getUpdatedBy());
    }

    @Test
    void itsChecksKeepTheirRowsMarkedDeleted() throws Exception {
        RubricVersion version = rows(VITALS, "2.1.0").get(0);
        List<RubricCheck> live = checksOf(version.getRubricVersionId()).stream().filter(c -> !c.isDeleted()).toList();
        assertThat(live).isNotEmpty();

        softDeleted(VITALS, "2.1.0", "pat");

        List<RubricCheck> after = checksOf(version.getRubricVersionId());
        assertThat(after).extracting(RubricCheck::getCheckId)
                .containsAll(live.stream().map(RubricCheck::getCheckId).toList());
        assertThat(after).allMatch(RubricCheck::isDeleted);
    }

    @Test
    void theSoftDeleteIsInTheRubricsHistory() throws Exception {
        String checksum = rows(SEMVER_ORDER, "2.0.0").get(0).getChecksum();

        softDeleted(SEMVER_ORDER, "2.0.0", "pat-deleter");

        List<RubricLifecycleEvent> deletions = eventRepository.findByRubricIdOrderByOccurredAtDesc(SEMVER_ORDER).stream()
                .filter(e -> e.getAction() == RubricLifecycleAction.DELETED).toList();
        assertThat(deletions).singleElement().satisfies(e -> {
            assertThat(e.getSemver()).isEqualTo("2.0.0");
            assertThat(e.getActor()).isEqualTo("pat-deleter");
            assertThat(e.getChecksum()).isEqualTo(checksum);
        });
    }

    @Test
    void theOtherVersionsOfTheRubricAreNotTouched() throws Exception {
        List<String> others = List.of("1.9.0", "2.0.0", "1.2.0");
        List<String> checksums = others.stream().map(s -> rows(SEMVER_ORDER, s).get(0).getChecksum()).toList();

        softDeleted(SEMVER_ORDER, "1.10.0", "pat");

        for (int i = 0; i < others.size(); i++) {
            RubricVersion v = rows(SEMVER_ORDER, others.get(i)).get(0);
            assertThat(v.isDeleted()).isFalse();
            assertThat(v.getDeletedAt()).isNull();
            assertThat(v.getDeletedBy()).isNull();
            assertThat(v.getChecksum()).isEqualTo(checksums.get(i));
            assertThat(checksOf(v.getRubricVersionId())).anyMatch(c -> !c.isDeleted());
        }
    }

    @ParameterizedTest(name = "the draft sample {0} can be soft deleted")
    @MethodSource("draftSampleIds")
    void everyDraftSampleCanBeSoftDeleted(String id) throws Exception {
        softDeleted(id, semverOf(id), "pat");

        assertThat(getVersionRaw(id, semverOf(id)).getResponse().getStatus()).isEqualTo(404);
        assertThat(rows(id, semverOf(id))).singleElement().matches(RubricVersion::isDeleted);
    }

    @Test
    void theSemverIsPutInCanonicalForm() throws Exception {
        softDeleted(SEMVER_ORDER, "01.010.0", "pat");

        assertThat(rows(SEMVER_ORDER, "1.10.0")).singleElement().matches(RubricVersion::isDeleted);
    }

    // ---- what cannot be soft deleted --------------------------------------------------------------------------

    @Test
    void aPublishedVersionIsRefusedAndLeftAlone() throws Exception {
        JsonNode p = problem(softDeleteRaw(CONDITION, "1.0.0", "pat", null), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot delete " + CONDITION + " v1.0.0: status is PUBLISHED");
        assertThat(rows(CONDITION, "1.0.0")).singleElement().matches(v -> !v.isDeleted());
        getVersionOk(CONDITION, "1.0.0");
    }

    @Test
    void aRetiredVersionIsRefusedAndLeftAlone() throws Exception {
        JsonNode p = problem(softDeleteRaw(CONDITION, "1.1.0", "pat", null), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot delete " + CONDITION + " v1.1.0: status is RETIRED");
        assertThat(rows(CONDITION, "1.1.0")).singleElement().matches(v -> !v.isDeleted());
    }

    @Test
    void anUnknownRubricIsNotFound() throws Exception {
        JsonNode p = problem(softDeleteRaw("no-such-rubric", "1.0.0", "pat", null), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: no-such-rubric 1.0.0");
    }

    @Test
    void anUnknownSemverIsNotFound() throws Exception {
        JsonNode p = problem(softDeleteRaw(CURRENCY_ONLY, "9.9.9", "pat", null), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: " + CURRENCY_ONLY + " 9.9.9");
    }

    @Test
    void aVersionAlreadySoftDeletedIsNotFoundAndNothingMoreIsRecorded() throws Exception {
        softDeleted(SEMVER_ORDER, "1.10.0", "first");
        RubricVersion first = rows(SEMVER_ORDER, "1.10.0").get(0);
        int events = eventRepository.findByRubricIdOrderByOccurredAtDesc(SEMVER_ORDER).size();

        JsonNode p = problem(softDeleteRaw(SEMVER_ORDER, "1.10.0", "second", null), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: " + SEMVER_ORDER + " 1.10.0");
        RubricVersion still = rows(SEMVER_ORDER, "1.10.0").get(0);
        assertThat(still.getDeletedBy()).isEqualTo("first");
        assertThat(still.getDeletedAt().toInstant()).isEqualTo(first.getDeletedAt().toInstant());
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(SEMVER_ORDER)).hasSize(events);
    }

    @Test
    void aSoftDeletedVersionCannotBePublishedOrRetired() throws Exception {
        softDeleted(SEMVER_ORDER, "1.10.0", "pat");

        problem(mvc.perform(post(BASE + "/" + SEMVER_ORDER + "/versions/1.10.0/$publish")).andReturn(), 404);
        problem(mvc.perform(post(BASE + "/" + SEMVER_ORDER + "/versions/1.10.0/$retire")).andReturn(), 404);
        problem(mvc.perform(delete(BASE + "/" + SEMVER_ORDER + "/versions/1.10.0")).andReturn(), 404);
        assertThat(rows(SEMVER_ORDER, "1.10.0")).singleElement().matches(RubricVersion::isDeleted);
    }

    // ---- If-Match -----------------------------------------------------------------------------------------------

    @ParameterizedTest(name = "If-Match as {0}")
    @ValueSource(strings = {"\"%s\"", "W/\"%s\"", "%s"})
    void theChecksumLastReadAllowsTheSoftDelete(String format) throws Exception {
        String checksum = getVersionOk(CURRENCY_ONLY, "1.0.0").get("checksum").asText();

        MvcResult r = softDeleteRaw(CURRENCY_ONLY, "1.0.0", "pat", format.formatted(checksum.toUpperCase()));

        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(204);
        assertThat(rows(CURRENCY_ONLY, "1.0.0")).singleElement().matches(RubricVersion::isDeleted);
    }

    @Test
    void aStaleChecksumIsRefusedAndNothingIsMarked() throws Exception {
        JsonNode p = problem(softDeleteRaw(CURRENCY_ONLY, "1.0.0", "pat", "\"stale\""), 412);

        assertThat(p.get("detail").asText())
                .isEqualTo("Rubric " + CURRENCY_ONLY + " v1.0.0 has been changed since it was read; read it again before saving");
        RubricVersion v = rows(CURRENCY_ONLY, "1.0.0").get(0);
        assertThat(v.isDeleted()).isFalse();
        assertThat(checksOf(v.getRubricVersionId())).anyMatch(c -> !c.isDeleted());
    }

    // ---- hidden from every read -----------------------------------------------------------------------------------

    @Test
    void itIsHiddenFromTheVersionReadsOfItsRubric() throws Exception {
        softDeleted(SEMVER_ORDER, "1.10.0", "pat");

        problem(getVersionRaw(SEMVER_ORDER, "1.10.0"), 404);
        assertThat(getStatus("/" + SEMVER_ORDER + "/versions/1.10.0/definition")).isEqualTo(404);
        // E6's list of every version of the rubric, read through another version
        assertThat(semvers(getVersionOk(SEMVER_ORDER, "2.0.0").get("rubricVersions")))
                .containsExactly("2.0.0", "1.9.0", "1.2.0");
        assertThat(semvers(getOk("/" + SEMVER_ORDER + "/versions"))).containsExactly("2.0.0", "1.9.0", "1.2.0");
        assertThat(semvers(getOk("/" + SEMVER_ORDER).get("versions"))).containsExactly("2.0.0", "1.9.0", "1.2.0");
    }

    @Test
    void itIsHiddenFromTheSearches() throws Exception {
        softDeleted(SEMVER_ORDER, "1.10.0", "pat");

        assertThat(versions(searchOk("{\"search\":\"" + SEMVER_ORDER + "\"}"), SEMVER_ORDER))
                .containsExactly("2.0.0:DRAFT", "1.9.0:DRAFT", "1.2.0:DRAFT");
        assertThat(versions(searchOk("{\"status\":[\"DRAFT\"],\"size\":100}"), SEMVER_ORDER))
                .doesNotContain("1.10.0:DRAFT");
        // the GET /rubrics list reads through these two (this harness has no Pageable resolver for the endpoint itself)
        assertThat(registry.searchRubrics(new RubricSearch(null, SEMVER_ORDER, null), PageRequest.of(0, 100)))
                .extracting(Rubric::getRubricId).containsExactly(SEMVER_ORDER);
        assertThat(registry.versionsByRubricId(List.of(SEMVER_ORDER), null).get(SEMVER_ORDER))
                .extracting(RubricVersion::getSemver).containsExactly("2.0.0", "1.9.0", "1.2.0");
        JsonNode ids = searchRubricIds(SEMVER_ORDER);
        assertThat(ids.get(0).get("versions")).extracting(v -> v.get("semver").asText()).containsExactly("2.0.0", "1.9.0", "1.2.0");
    }

    @Test
    void itIsNotCountedInTheStatusCounts() throws Exception {
        long drafts = searchOk("{}").get("statusCounts").get("DRAFT").asLong();

        softDeleted(SEMVER_ORDER, "1.10.0", "pat");

        assertThat(searchOk("{}").get("statusCounts").get("DRAFT").asLong()).isEqualTo(drafts - 1);
    }

    @Test
    void itsSemverIsFreeAgainForTheIdAndSemverCheck() throws Exception {
        softDeleted(SEMVER_ORDER, "2.0.0", "pat");

        JsonNode check = getOk("/" + SEMVER_ORDER + "/versions/2.0.0/$validate-id-semver");
        assertThat(check.get("id").get("exists").asBoolean()).isTrue();
        assertThat(check.get("semver").get("exists").asBoolean()).isFalse();
        assertThat(check.get("semver").has("existingStatus")).isFalse();
        // the suggestion is from the live versions: 1.10.0 is now the highest
        assertThat(check.get("suggestedSemver").asText()).isEqualTo("1.10.1");
    }

    // ---- the rubric's last live version -----------------------------------------------------------------------------

    @Test
    void aRubricWhoseVersionsAreAllSoftDeletedIsHiddenButKeepsItsRow() throws Exception {
        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");

        assertThat(getStatus("/" + CURRENCY_ONLY)).isEqualTo(404);
        assertThat(getStatus("/" + CURRENCY_ONLY + "/versions")).isEqualTo(404);
        assertThat(getStatus("/" + CURRENCY_ONLY + "/events")).isEqualTo(404);
        assertThat(ids(searchOk("{\"size\":100}"))).doesNotContain(CURRENCY_ONLY);
        assertThat(registry.searchRubrics(RubricSearch.ANY, PageRequest.of(0, 100)))
                .extracting(Rubric::getRubricId).doesNotContain(CURRENCY_ONLY);
        assertThat(registry.listRubrics(null, PageRequest.of(0, 100)))
                .extracting(Rubric::getRubricId).doesNotContain(CURRENCY_ONLY);
        assertThat(searchRubricIds(CURRENCY_ONLY)).isEmpty();
        JsonNode check = getOk("/" + CURRENCY_ONLY + "/versions/1.0.0/$validate-id-semver");
        assertThat(check.get("id").get("exists").asBoolean()).isFalse();
        assertThat(check.get("semver").get("exists").asBoolean()).isFalse();
        assertThat(check.get("suggestedSemver").asText()).isEqualTo("1.0.0");

        // the row and the history are kept, for a new version to reuse
        assertThat(rubricRepository.findById(CURRENCY_ONLY)).isPresent();
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY)).isNotEmpty();
    }

    @Test
    void savingANewVersionShowsTheRubricAgain() throws Exception {
        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");

        saveSynthetic(CURRENCY_ONLY, "2.0.0", "Currency Again");

        assertThat(semvers(getOk("/" + CURRENCY_ONLY).get("versions"))).containsExactly("2.0.0");
        assertThat(ids(searchOk("{\"size\":100}"))).contains(CURRENCY_ONLY);
        // its history runs on: the first save, the soft delete, the new save
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY))
                .extracting(e -> e.getAction() + " " + e.getSemver())
                .containsExactlyInAnyOrder("REGISTERED 1.0.0", "DELETED 1.0.0", "REGISTERED 2.0.0");
    }

    // ---- saving the semver again ------------------------------------------------------------------------------------

    @Test
    void theSemverCanBeSavedAgainAsANewVersion() throws Exception {
        RubricVersion old = rows(CURRENCY_ONLY, "1.0.0").get(0);
        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");

        saveSynthetic(CURRENCY_ONLY, "1.0.0", "Currency Reborn");

        List<RubricVersion> rows = rows(CURRENCY_ONLY, "1.0.0");
        assertThat(rows).hasSize(2);
        RubricVersion kept = rows.get(0);
        RubricVersion fresh = rows.get(1);
        // the soft deleted version is kept as it was
        assertThat(kept.getRubricVersionId()).isEqualTo(old.getRubricVersionId());
        assertThat(kept.isDeleted()).isTrue();
        assertThat(kept.getChecksum()).isEqualTo(old.getChecksum());
        assertThat(checksOf(kept.getRubricVersionId())).allMatch(RubricCheck::isDeleted);
        // the new one is a fresh DRAFT with its own row and checks
        assertThat(fresh.getRubricVersionId()).isNotEqualTo(old.getRubricVersionId());
        assertThat(fresh.isDeleted()).isFalse();
        assertThat(fresh.getDeletedAt()).isNull();
        assertThat(fresh.getDeletedBy()).isNull();
        assertThat(fresh.getCreatedBy()).isEqualTo("saver");
        assertThat(fresh.getDryRunCompletedAt()).isNull();
        assertThat(checksOf(fresh.getRubricVersionId())).isNotEmpty().allMatch(c -> !c.isDeleted());

        JsonNode read = getVersionOk(CURRENCY_ONLY, "1.0.0");
        assertThat(read.get("rubricVersionId").asLong()).isEqualTo(fresh.getRubricVersionId());
        assertThat(read.get("description").asText()).isEqualTo("Currency Reborn");
        assertThat(read.get("status").asText()).isEqualTo("DRAFT");
    }

    @Test
    void theSemverCanBeSoftDeletedAndSavedAgainManyTimes() throws Exception {
        for (int i = 1; i <= 3; i++) {
            softDeleted(CURRENCY_ONLY, "1.0.0", "pat-" + i);
            saveSynthetic(CURRENCY_ONLY, "1.0.0", "Round " + i);
        }

        List<RubricVersion> rows = rows(CURRENCY_ONLY, "1.0.0");
        assertThat(rows).hasSize(4);
        assertThat(rows.subList(0, 3)).allMatch(RubricVersion::isDeleted);
        assertThat(rows.subList(0, 3)).extracting(RubricVersion::getDeletedBy)
                .containsExactly("pat-1", "pat-2", "pat-3");
        assertThat(rows.get(3).isDeleted()).isFalse();
        assertThat(getVersionOk(CURRENCY_ONLY, "1.0.0").get("description").asText()).isEqualTo("Round 3");
    }

    @Test
    void savingTheLiveVersionAgainReplacesItAndNeverAddsASecondLiveRow() throws Exception {
        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");
        saveSynthetic(CURRENCY_ONLY, "1.0.0", "First");

        saveSynthetic(CURRENCY_ONLY, "1.0.0", "Second");

        List<RubricVersion> live = rows(CURRENCY_ONLY, "1.0.0").stream().filter(v -> !v.isDeleted()).toList();
        assertThat(live).singleElement().extracting(RubricVersion::getTitle).isEqualTo("Second");
    }

    @Test
    void theNewVersionCanBePublished() throws Exception {
        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");
        saveSynthetic(CURRENCY_ONLY, "1.0.0", "Currency Reborn");

        MvcResult r = mvc.perform(post(BASE + "/" + CURRENCY_ONLY + "/versions/1.0.0/$publish")).andReturn();

        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        List<RubricVersion> rows = rows(CURRENCY_ONLY, "1.0.0");
        assertThat(rows.get(0).isDeleted()).isTrue();
        assertThat(rows.get(0).getStatus().name()).isEqualTo("DRAFT");
        assertThat(rows.get(1).getStatus().name()).isEqualTo("PUBLISHED");
    }

    @Test
    void aPublishedSemverStaysTakenAfterADraftOfAnotherSemverIsSoftDeleted() throws Exception {
        softDeleted(SPLIT_DIMS, "1.1.0", "pat");

        MvcResult r = mvc.perform(post(BASE + "/" + SPLIT_DIMS + "/versions")
                .contentType(MediaType.APPLICATION_JSON)
                .content(json(synthetic(SPLIT_DIMS, "1.0.0", "Split Dims", "split-owner", "CONFORMANCE")))
                .principal(() -> "saver")).andReturn();

        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(409);
    }

    // ---- the rubric shows nothing of a soft deleted version -------------------------------------------------------

    private void saveAs(String rubricId, String semver, String title, String owner) throws Exception {
        save(rubricId, json(synthetic(rubricId, semver, title, owner, "CURRENCY")), MediaType.APPLICATION_JSON,
                "saver");
        em.flush();
        em.clear();
    }

    private static OffsetDateTime time(JsonNode node, String field) {
        return OffsetDateTime.parse(node.get(field).asText());
    }

    @Test
    void theRubricTakesBackTheTitleOwnerAndUpdatedAtOfItsLatestLiveVersion() throws Exception {
        saveAs(CURRENCY_ONLY, "2.0.0", "Currency Two", "two-owner");
        assertThat(getOk("/" + CURRENCY_ONLY).get("description").asText()).isEqualTo("Currency Two");

        softDeleted(CURRENCY_ONLY, "2.0.0", "pat");

        RubricVersion live = rows(CURRENCY_ONLY, "1.0.0").get(0);
        JsonNode rubric = getOk("/" + CURRENCY_ONLY);
        assertThat(rubric.get("description").asText()).isEqualTo("Currency Only");
        assertThat(rubric.get("owner").asText()).isEqualTo("cur-owner");
        assertThat(time(rubric, "updatedAt")).isAtSameInstantAs(live.getUpdatedAt());
        JsonNode version = getVersionOk(CURRENCY_ONLY, "1.0.0");
        assertThat(version.get("rubricDescription").asText()).isEqualTo("Currency Only");
        assertThat(version.get("rubricOwner").asText()).isEqualTo("cur-owner");
        assertThat(textValues(getOk("/$owners"))).contains("cur-owner").doesNotContain("two-owner");
        // the search looks in the rubric's title and owner too, and finds nothing of the deleted version there
        assertThat(ids(searchOk("{\"search\":\"Currency Two\"}"))).doesNotContain(CURRENCY_ONLY);
        assertThat(ids(searchOk("{\"search\":\"two-owner\"}"))).doesNotContain(CURRENCY_ONLY);
        JsonNode listed = searchOk("{\"search\":\"" + CURRENCY_ONLY + "\"}").get("content").get(0);
        assertThat(listed.get("rubricDescription").asText()).isEqualTo("Currency Only");
        assertThat(listed.get("rubricOwner").asText()).isEqualTo("cur-owner");
    }

    @Test
    void softDeletingAnOlderVersionLeavesTheRubricAsItsLatestSaveLeftIt() throws Exception {
        saveAs(CURRENCY_ONLY, "2.0.0", "Currency Two", "two-owner");

        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");

        JsonNode rubric = getOk("/" + CURRENCY_ONLY);
        assertThat(rubric.get("description").asText()).isEqualTo("Currency Two");
        assertThat(rubric.get("owner").asText()).isEqualTo("two-owner");
        assertThat(time(rubric, "updatedAt")).isAtSameInstantAs(rows(CURRENCY_ONLY, "2.0.0").get(0).getUpdatedAt());
    }

    @Test
    void aHiddenRubricComesBackDatedByTheSaveThatBringsItBack() throws Exception {
        OffsetDateTime firstCreated = time(getOk("/" + CURRENCY_ONLY), "createdAt");
        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");
        OffsetDateTime deletedAt = rows(CURRENCY_ONLY, "1.0.0").get(0).getDeletedAt();

        saveAs(CURRENCY_ONLY, "3.0.0", "Currency Back", "back-owner");

        JsonNode rubric = getOk("/" + CURRENCY_ONLY);
        OffsetDateTime createdAt = time(rubric, "createdAt");
        assertThat(createdAt).isAfter(firstCreated).isAfterOrEqualTo(deletedAt);
        assertThat(time(rubric, "updatedAt")).isAfterOrEqualTo(createdAt);
        assertThat(rubric.get("description").asText()).isEqualTo("Currency Back");
        assertThat(rubric.get("owner").asText()).isEqualTo("back-owner");
        assertThat(semvers(rubric.get("versions"))).containsExactly("3.0.0");
        JsonNode listed = searchOk("{\"search\":\"" + CURRENCY_ONLY + "\"}").get("content").get(0);
        assertThat(time(listed, "createdAt")).isAtSameInstantAs(createdAt);
    }

    @Test
    void aNewVersionOfARubricWithALiveVersionKeepsItsCreatedAt() throws Exception {
        OffsetDateTime firstCreated = time(getOk("/" + CURRENCY_ONLY), "createdAt");
        saveAs(CURRENCY_ONLY, "2.0.0", "Currency Two", "two-owner");
        softDeleted(CURRENCY_ONLY, "2.0.0", "pat");

        saveAs(CURRENCY_ONLY, "3.0.0", "Currency Three", "three-owner");

        assertThat(time(getOk("/" + CURRENCY_ONLY), "createdAt")).isAtSameInstantAs(firstCreated);
    }

    // ---- the existing delete, next to soft deleted versions -------------------------------------------------------

    @Test
    void theExistingDeleteOfTheLastLiveVersionKeepsTheRubricWhileSoftDeletedOnesRemain() throws Exception {
        softDeleted(CURRENCY_ONLY, "1.0.0", "pat");
        saveSynthetic(CURRENCY_ONLY, "2.0.0", "Currency Two");

        MvcResult r = mvc.perform(delete(BASE + "/" + CURRENCY_ONLY + "/versions/2.0.0")).andReturn();

        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(204);
        assertThat(rows(CURRENCY_ONLY, "2.0.0")).isEmpty();
        assertThat(rows(CURRENCY_ONLY, "1.0.0")).singleElement().matches(RubricVersion::isDeleted);
        assertThat(rubricRepository.findById(CURRENCY_ONLY)).isPresent();
        assertThat(getStatus("/" + CURRENCY_ONLY)).isEqualTo(404);
    }
}
