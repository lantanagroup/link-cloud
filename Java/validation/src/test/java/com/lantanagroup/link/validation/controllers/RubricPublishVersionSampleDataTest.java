package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.node.ObjectNode;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.EnumSource;
import org.junit.jupiter.params.provider.MethodSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.context.annotation.Import;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MvcResult;

import java.nio.charset.StandardCharsets;
import java.time.Instant;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.List;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.delete;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;

/**
 * {@code POST /rubrics/{rubricId}/versions/{semver}/$publish}, checked against the contract on the sample rubrics:
 * what a publish returns, what it leaves alone, the dry-run gate, and every 404 and 409.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricPublishVersionSampleDataTest extends RubricSampleDataTestBase {

    // ---- calls ------------------------------------------------------------------------------------------------

    private MvcResult publishRaw(String rubricId, String semver, String actor) throws Exception {
        return mvc.perform(post(BASE + "/" + rubricId + "/versions/" + semver + "/$publish")
                .principal(() -> actor)).andReturn();
    }

    private JsonNode body(MvcResult r) throws Exception {
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
    }

    private JsonNode published(String rubricId, String semver, String actor) throws Exception {
        MvcResult r = publishRaw(rubricId, semver, actor);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        JsonNode envelope = body(r);
        assertThat(envelope.get("status").asInt()).isEqualTo(200);
        assertThat(envelope.get("message").asText()).isEqualTo("Rubric version published");
        assertThat(envelope.has("timestamp")).isTrue();
        return envelope.get("data");
    }

    private JsonNode problem(MvcResult r, int status) throws Exception {
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(status);
        JsonNode p = body(r);
        assertThat(p.fieldNames()).toIterable().contains("type", "title", "status", "detail", "instance");
        assertThat(p.get("status").asInt()).isEqualTo(status);
        return p;
    }

    private static String semverOf(String id) {
        return SAMPLE_TREE.get(id).get("semver").asText();
    }

    private static Instant instant(JsonNode n) {
        return OffsetDateTime.parse(n.asText()).toInstant();
    }

    /** The 14 samples that are still a single DRAFT after the seed. */
    static Stream<String> draftSampleIds() {
        return SAMPLE_IDS.stream().filter(id -> !id.equals(CONDITION) && !id.equals(ENCOUNTER) && !id.equals(VITALS));
    }

    private void recordDryRun(String rubricId, String semver, RubricResultStatus status) {
        Long versionId = versionRepository.findByRubricIdAndSemverAndDeletedFalse(rubricId, semver).orElseThrow()
                .getRubricVersionId();
        versionRepository.recordDryRun(versionId, status, OffsetDateTime.now());
        em.flush();
        em.clear();
    }

    // ---- what a publish returns -------------------------------------------------------------------------------

    @ParameterizedTest(name = "publishing the draft {0}")
    @MethodSource("draftSampleIds")
    void everyDraftSampleCanBePublished(String id) throws Exception {
        String semver = semverOf(id);
        JsonNode before = getVersionOk(id, semver);

        JsonNode data = published(id, semver, "pat-publisher");

        assertThat(data.get("rubricId").asText()).isEqualTo(id);
        assertThat(data.get("semver").asText()).isEqualTo(semver);
        assertThat(data.get("status").asText()).isEqualTo("PUBLISHED");
        assertThat(data.get("rubricVersionId").asLong()).isEqualTo(before.get("rubricVersionId").asLong());
        // the definition is not touched by a publish
        assertThat(data.get("checksum").asText()).isEqualTo(before.get("checksum").asText());
        // (a read returns these inside the definition)
        JsonNode definition = before.get("definition");
        assertThat(data.get("dimensions")).isEqualTo(definition.get("dimensions"));
        assertThat(data.get("scoringPolicy")).isEqualTo(definition.get("scoringPolicy"));
        assertThat(data.path("applicableContext")).isEqualTo(definition.path("applicableContext"));
        assertThat(data.path("description")).isEqualTo(before.path("description"));
        assertThat(data.path("owner")).isEqualTo(before.path("owner"));
        // who and when
        assertThat(data.get("publishedBy").asText()).isEqualTo("pat-publisher");
        assertThat(data.get("publishedAt").asText()).endsWith("Z");
        assertThat(instant(data.get("publishedAt"))).isAfterOrEqualTo(instant(before.get("createdAt")));
        // and what a publish leaves alone
        assertThat(instant(data.get("createdAt"))).isEqualTo(instant(before.get("createdAt")));
        assertThat(data.get("createdBy").asText()).isEqualTo(before.get("createdBy").asText());
        assertThat(instant(data.get("updatedAt"))).isEqualTo(instant(before.get("updatedAt")));
        assertThat(data.get("updatedBy").asText()).isEqualTo(before.get("updatedBy").asText());
    }

    @Test
    void theResponseHoldsOnlyTheFieldsTheContractListsAndNoNulls() throws Exception {
        JsonNode data = published(CURRENCY_ONLY, "1.0.0", "pat");

        List<String> allowed = List.of("rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver", "status",
                "description", "owner", "checksum", "dimensions", "applicableContext", "scoringPolicy", "createdAt",
                "createdBy", "updatedAt", "updatedBy", "publishedAt", "publishedBy", "dryRunCompletedAt",
                "dryRunStatus");
        List<String> names = new ArrayList<>();
        data.fieldNames().forEachRemaining(names::add);
        assertThat(names).isSubsetOf(allowed);
        assertThat(names).contains("rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver", "status",
                "description", "owner", "checksum", "dimensions", "scoringPolicy", "createdAt", "createdBy", "updatedAt",
                "updatedBy", "publishedAt", "publishedBy");
        data.fields().forEachRemaining(e -> assertThat(e.getValue().isNull()).as(e.getKey()).isFalse());
        // a retire's fields are not in a publish's response
        assertThat(data.has("retiredAt")).isFalse();
        assertThat(data.has("retiredBy")).isFalse();
        assertThat(data.has("retiredFrom")).isFalse();
        assertThat(data.has("checkCount")).isFalse();
        // no dry run yet: both are left out
        assertThat(data.has("dryRunCompletedAt")).isFalse();
        assertThat(data.has("dryRunStatus")).isFalse();
    }

    @Test
    void rubricTitleAndOwnerAreTheRubricsCurrentOnesAndCanDifferFromTheVersions() throws Exception {
        // the contract's example: the rubric took "Team A" from the last version saved (1.0.0); 2.0.0 is Team B's
        JsonNode data = published(CONTRACT_EXAMPLE, "2.0.0", "pat");

        assertThat(data.get("rubricOwner").asText()).isEqualTo("Team A");
        assertThat(data.get("owner").asText()).isEqualTo("Team B");
        assertThat(data.get("rubricDescription").asText()).isEqualTo("Vitals Check");
        assertThat(data.get("description").asText()).isEqualTo("Vitals Check");
    }

    @Test
    void aVersionWithNoTitleOrOwnerLeavesThemOut() throws Exception {
        JsonNode data = published(UNTITLED, "1.0.0", "pat");

        assertThat(data.has("description")).isFalse();
        assertThat(data.has("owner")).isFalse();
        // the rubric falls back to its id for a title
        assertThat(data.get("rubricDescription").asText()).isEqualTo(UNTITLED);
        assertThat(data.has("rubricOwner")).isFalse();
    }

    @Test
    void theContractsOwnExampleVersionComesBackPublished() throws Exception {
        JsonNode data = published(SPLIT_DIMS, "1.1.0", "pat");

        assertThat(data.get("status").asText()).isEqualTo("PUBLISHED");
        assertThat(data.get("dimensions")).hasSize(1);
        assertThat(data.get("dimensions").get(0).asText()).isEqualTo("CONFORMANCE");
    }

    // ---- what a publish does ----------------------------------------------------------------------------------

    @Test
    void aPublishedVersionReadsBackAsPublishedWithTheSameDetails() throws Exception {
        JsonNode data = published(CURRENCY_ONLY, "1.0.0", "pat");

        JsonNode read = getVersionOk(CURRENCY_ONLY, "1.0.0");
        assertThat(read.get("status").asText()).isEqualTo("PUBLISHED");
        assertThat(read.get("publishedBy").asText()).isEqualTo("pat");
        assertThat(instant(read.get("publishedAt"))).isEqualTo(instant(data.get("publishedAt")));
        assertThat(read.get("checksum").asText()).isEqualTo(data.get("checksum").asText());
        assertThat(instant(read.get("updatedAt"))).isEqualTo(instant(data.get("updatedAt")));
    }

    @Test
    void aPublishedVersionIsFoundByTheStatusFilter() throws Exception {
        assertThat(allIds("{\"status\":[\"PUBLISHED\"]}")).doesNotContain(CURRENCY_ONLY);

        published(CURRENCY_ONLY, "1.0.0", "pat");

        assertThat(allIds("{\"status\":[\"PUBLISHED\"]}")).contains(CURRENCY_ONLY);
        assertThat(allIds("{\"status\":[\"DRAFT\"]}")).doesNotContain(CURRENCY_ONLY);
    }

    @Test
    void publishingOneVersionLeavesTheRubricsOtherVersionsAlone() throws Exception {
        published(SEMVER_ORDER, "1.2.0", "pat");

        assertThat(versions(searchOk("{\"search\":\"" + SEMVER_ORDER + "\"}"), SEMVER_ORDER))
                .containsExactlyInAnyOrder("2.0.0:DRAFT", "1.10.0:DRAFT", "1.9.0:DRAFT", "1.2.0:PUBLISHED");
    }

    @Test
    void aPublishIsRecordedInTheLifecycleLog() throws Exception {
        JsonNode data = published(CURRENCY_ONLY, "1.0.0", "pat");

        List<RubricLifecycleEvent> events = eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY);
        assertThat(events).extracting(RubricLifecycleEvent::getAction)
                .containsExactlyInAnyOrder(RubricLifecycleAction.REGISTERED, RubricLifecycleAction.PUBLISHED);
        RubricLifecycleEvent event = events.stream()
                .filter(e -> e.getAction() == RubricLifecycleAction.PUBLISHED).findFirst().orElseThrow();
        assertThat(event.getActor()).isEqualTo("pat");
        assertThat(event.getSemver()).isEqualTo("1.0.0");
        assertThat(event.getChecksum()).isEqualTo(data.get("checksum").asText());
    }

    @Test
    void aPublishedVersionCannotBeSavedOverOrDeleted() throws Exception {
        published(CURRENCY_ONLY, "1.0.0", "pat");

        MvcResult save = mvc.perform(post(BASE + "/" + CURRENCY_ONLY + "/versions")
                .contentType(MediaType.APPLICATION_JSON)
                .content(json(synthetic(CURRENCY_ONLY, "1.0.0", "Changed", "cur-owner", "CURRENCY")))).andReturn();
        problem(save, 409);
        MvcResult delete = mvc.perform(delete(BASE + "/" + CURRENCY_ONLY + "/versions/1.0.0")).andReturn();
        problem(delete, 409);
        assertThat(getVersionOk(CURRENCY_ONLY, "1.0.0").get("description").asText()).isEqualTo("Currency Only");
    }

    // ---- the semver in the path -------------------------------------------------------------------------------

    @ParameterizedTest(name = "semver {0} is read as 1.9.0")
    @ValueSource(strings = {"1.9.0", "01.9.0", "1.09.0", "01.09.00"})
    void aLeadingZeroSemverIsReadWithoutIt(String semver) throws Exception {
        JsonNode data = published(SEMVER_ORDER, semver, "pat");

        assertThat(data.get("semver").asText()).isEqualTo("1.9.0");
        assertThat(getVersionOk(SEMVER_ORDER, "1.9.0").get("status").asText()).isEqualTo("PUBLISHED");
    }

    // ---- the dry-run gate -------------------------------------------------------------------------------------

    @Test
    void withTheGateOffAVersionWithNoDryRunIsPublished() throws Exception {
        dryRunConfig.setRequiredForPublish(false);

        published(CURRENCY_ONLY, "1.0.0", "pat");
    }

    @Test
    void withTheGateOnAVersionWithNoDryRunIs409() throws Exception {
        dryRunConfig.setRequiredForPublish(true);

        JsonNode p = problem(publishRaw(CURRENCY_ONLY, "1.0.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot publish " + CURRENCY_ONLY + " v1.0.0: no dry run has "
                + "been completed for this version; a completed dry run (any resulting status) is required before "
                + "publish");
        assertThat(getVersionOk(CURRENCY_ONLY, "1.0.0").get("status").asText()).isEqualTo("DRAFT");
    }

    @ParameterizedTest(name = "a dry run that ended {0} lets the version be published")
    @EnumSource(RubricResultStatus.class)
    void withTheGateOnAnyCompletedDryRunCounts(RubricResultStatus result) throws Exception {
        dryRunConfig.setRequiredForPublish(true);
        recordDryRun(CURRENCY_ONLY, "1.0.0", result);

        JsonNode data = published(CURRENCY_ONLY, "1.0.0", "pat");

        assertThat(data.get("dryRunStatus").asText()).isEqualTo(result.name());
        assertThat(data.has("dryRunCompletedAt")).isTrue();
        assertThat(data.get("dryRunCompletedAt").asText()).isNotBlank();
    }

    @Test
    void withTheGateOffTheDryRunThereIsIsStillShown() throws Exception {
        recordDryRun(CURRENCY_ONLY, "1.0.0", RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);

        JsonNode data = published(CURRENCY_ONLY, "1.0.0", "pat");

        assertThat(data.get("dryRunStatus").asText()).isEqualTo("ACCEPTABLE_WITH_WARNINGS");
    }

    @Test
    void aSaveThatChangesTheDefinitionVoidsTheDryRun() throws Exception {
        dryRunConfig.setRequiredForPublish(true);
        recordDryRun(CURRENCY_ONLY, "1.0.0", RubricResultStatus.ACCEPTABLE);

        save(CURRENCY_ONLY, json(synthetic(CURRENCY_ONLY, "1.0.0", "Currency Only Changed", "cur-owner", "CURRENCY")),
                MediaType.APPLICATION_JSON, "loader");
        em.flush();
        em.clear();

        problem(publishRaw(CURRENCY_ONLY, "1.0.0", "pat"), 409);
    }

    @Test
    void aSaveThatChangesNothingKeepsTheDryRun() throws Exception {
        dryRunConfig.setRequiredForPublish(true);
        recordDryRun(CURRENCY_ONLY, "1.0.0", RubricResultStatus.ACCEPTABLE);

        save(CURRENCY_ONLY, json(synthetic(CURRENCY_ONLY, "1.0.0", "Currency Only", "cur-owner", "CURRENCY")),
                MediaType.APPLICATION_JSON, "loader");
        em.flush();
        em.clear();

        JsonNode data = published(CURRENCY_ONLY, "1.0.0", "pat");
        assertThat(data.get("dryRunStatus").asText()).isEqualTo("ACCEPTABLE");
    }

    @Test
    void theGateIsCheckedAfterTheStatus() throws Exception {
        dryRunConfig.setRequiredForPublish(true);

        // already published: the status is what is wrong, not the missing dry run
        JsonNode p = problem(publishRaw(CONDITION, "1.0.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot publish " + CONDITION + " v1.0.0: status is PUBLISHED");
    }

    // ---- 404 --------------------------------------------------------------------------------------------------

    @Test
    void anUnknownRubricIs404() throws Exception {
        JsonNode p = problem(publishRaw("no-such-rubric", "1.0.0", "pat"), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: no-such-rubric 1.0.0");
    }

    @Test
    void anUnknownVersionOfAKnownRubricIs404() throws Exception {
        JsonNode p = problem(publishRaw(CURRENCY_ONLY, "9.9.9", "pat"), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: " + CURRENCY_ONLY + " 9.9.9");
    }

    @Test
    void theNotFoundMessageNamesTheSemverInItsCanonicalForm() throws Exception {
        JsonNode p = problem(publishRaw(CURRENCY_ONLY, "09.09.09", "pat"), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: " + CURRENCY_ONLY + " 9.9.9");
    }

    @ParameterizedTest(name = "semver {0} is not a version")
    @ValueSource(strings = {"abc", "1.0", "1.0.0.0", "1.0.0-beta", "v1.0.0"})
    void aSemverThatIsNotAVersionIs404(String semver) throws Exception {
        problem(publishRaw(CURRENCY_ONLY, semver, "pat"), 404);
    }

    @Test
    void aNotFoundPublishChangesNothing() throws Exception {
        problem(publishRaw(CURRENCY_ONLY, "9.9.9", "pat"), 404);

        assertThat(getVersionOk(CURRENCY_ONLY, "1.0.0").get("status").asText()).isEqualTo("DRAFT");
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY)).hasSize(1);
    }

    // ---- 409 --------------------------------------------------------------------------------------------------

    @Test
    void publishingAPublishedVersionIs409() throws Exception {
        JsonNode p = problem(publishRaw(CONDITION, "1.0.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot publish " + CONDITION + " v1.0.0: status is PUBLISHED");
    }

    @Test
    void publishingARetiredVersionIs409() throws Exception {
        JsonNode p = problem(publishRaw(VITALS, "1.0.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot publish " + VITALS + " v1.0.0: status is RETIRED");
    }

    @Test
    void publishingARetiredAbandonedDraftIs409() throws Exception {
        problem(publishRaw(CONDITION, "1.1.0", "pat"), 409);
    }

    @Test
    void publishingTwiceIs409AndKeepsTheFirstPublish() throws Exception {
        JsonNode first = published(CURRENCY_ONLY, "1.0.0", "first");

        JsonNode p = problem(publishRaw(CURRENCY_ONLY, "1.0.0", "second"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot publish " + CURRENCY_ONLY + " v1.0.0: status is PUBLISHED");
        JsonNode read = getVersionOk(CURRENCY_ONLY, "1.0.0");
        assertThat(read.get("publishedBy").asText()).isEqualTo("first");
        assertThat(instant(read.get("publishedAt"))).isEqualTo(instant(first.get("publishedAt")));
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY)).extracting(
                RubricLifecycleEvent::getAction).containsOnlyOnce(RubricLifecycleAction.PUBLISHED);
    }

    @Test
    void aRefusedPublishChangesNothingOnTheVersion() throws Exception {
        JsonNode before = getVersionOk(VITALS, "1.0.0");

        problem(publishRaw(VITALS, "1.0.0", "pat"), 409);

        assertThat(getVersionOk(VITALS, "1.0.0")).isEqualTo(before);
    }

    // ---- the problem body -------------------------------------------------------------------------------------

    @Test
    void anErrorIsAProblemDetailNamingThePath() throws Exception {
        MvcResult r = publishRaw(CONDITION, "1.0.0", "pat");

        JsonNode p = problem(r, 409);
        assertThat(p.get("instance").asText()).isEqualTo(BASE + "/" + CONDITION + "/versions/1.0.0/$publish");
        assertThat(r.getResponse().getContentType()).contains("json");
    }

    // ---- publishing is enough for the version to be used as published -----------------------------------------

    @Test
    void thePublishedChecksumMatchesWhatASaveReturnedForThatDefinition() throws Exception {
        ObjectNode body = synthetic("publish-checksum", "1.0.0", "Checksum", "o", "CONFORMANCE");
        MvcResult saved = mvc.perform(post(BASE + "/publish-checksum/versions").contentType(MediaType.APPLICATION_JSON)
                .content(json(body))).andReturn();
        String savedChecksum = body(saved).get("data").get("checksum").asText();

        JsonNode data = published("publish-checksum", "1.0.0", "pat");

        assertThat(data.get("checksum").asText()).isEqualTo(savedChecksum);
    }
}
