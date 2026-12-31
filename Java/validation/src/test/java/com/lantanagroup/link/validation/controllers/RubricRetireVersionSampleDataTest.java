package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.entities.RubricLifecycleEvent;
import com.lantanagroup.link.validation.enums.RubricLifecycleAction;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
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
 * {@code POST /rubrics/{rubricId}/versions/{semver}/$retire}, checked against the contract on the sample rubrics:
 * what a retire of a draft and of a published version returns, what it leaves alone, the pipeline guard, and every
 * 404 and 409.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricRetireVersionSampleDataTest extends RubricSampleDataTestBase {

    // ---- calls ------------------------------------------------------------------------------------------------

    private MvcResult retireRaw(String rubricId, String semver, String actor) throws Exception {
        return mvc.perform(post(BASE + "/" + rubricId + "/versions/" + semver + "/$retire")
                .principal(() -> actor)).andReturn();
    }

    private JsonNode body(MvcResult r) throws Exception {
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
    }

    private JsonNode retired(String rubricId, String semver, String actor) throws Exception {
        MvcResult r = retireRaw(rubricId, semver, actor);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        JsonNode envelope = body(r);
        assertThat(envelope.get("status").asInt()).isEqualTo(200);
        assertThat(envelope.get("message").asText()).isEqualTo("Rubric version retired");
        assertThat(envelope.has("timestamp")).isTrue();
        return envelope.get("data");
    }

    // only a published version is retired, so a draft of the samples is published first
    private JsonNode publishedThenRetired(String rubricId, String semver, String actor) throws Exception {
        publish(rubricId, semver);
        return retired(rubricId, semver, actor);
    }

    private JsonNode problem(MvcResult r, int status) throws Exception {
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(status);
        JsonNode p = body(r);
        assertThat(p.fieldNames()).toIterable().contains("type", "title", "status", "detail", "instance");
        assertThat(p.get("status").asInt()).isEqualTo(status);
        return p;
    }

    private void publish(String rubricId, String semver) {
        lifecycle.publish(rubricId, semver, "publisher");
        em.flush();
        em.clear();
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

    // ---- a draft is not retired -------------------------------------------------------------------------------

    @ParameterizedTest(name = "retiring the draft {0} is 409 and changes nothing")
    @MethodSource("draftSampleIds")
    void aDraftSampleIsNotRetired(String id) throws Exception {
        String semver = semverOf(id);
        JsonNode before = getVersionOk(id, semver);

        JsonNode p = problem(retireRaw(id, semver, "pat-retirer"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot retire " + id + " v" + semver
                + ": status is DRAFT; only a PUBLISHED version can be retired, delete a draft instead");
        assertThat(getVersionOk(id, semver)).isEqualTo(before);
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(id)).extracting(RubricLifecycleEvent::getAction)
                .doesNotContain(RubricLifecycleAction.RETIRED);
    }

    @ParameterizedTest(name = "retiring {0} once published keeps its definition and audit")
    @MethodSource("draftSampleIds")
    void everyDraftSampleCanBeRetiredOncePublished(String id) throws Exception {
        String semver = semverOf(id);
        JsonNode before = getVersionOk(id, semver);

        JsonNode data = publishedThenRetired(id, semver, "pat-retirer");

        assertThat(data.get("rubricId").asText()).isEqualTo(id);
        assertThat(data.get("semver").asText()).isEqualTo(semver);
        assertThat(data.get("status").asText()).isEqualTo("RETIRED");
        assertThat(data.get("rubricVersionId").asLong()).isEqualTo(before.get("rubricVersionId").asLong());
        assertThat(data.get("retiredFrom").asText()).isEqualTo("PUBLISHED");
        assertThat(data.get("retiredBy").asText()).isEqualTo("pat-retirer");
        assertThat(data.get("retiredAt").asText()).endsWith("Z");
        assertThat(data.get("publishedBy").asText()).isEqualTo("publisher");
        // the definition and the audit are not touched by a retire
        assertThat(data.get("checksum").asText()).isEqualTo(before.get("checksum").asText());
        JsonNode definition = before.get("definition");
        assertThat(data.get("dimensions")).isEqualTo(definition.get("dimensions"));
        assertThat(data.get("scoringPolicy")).isEqualTo(definition.get("scoringPolicy"));
        assertThat(data.path("applicableContext")).isEqualTo(definition.path("applicableContext"));
        assertThat(data.path("description")).isEqualTo(before.path("description"));
        assertThat(data.path("owner")).isEqualTo(before.path("owner"));
        assertThat(instant(data.get("createdAt"))).isEqualTo(instant(before.get("createdAt")));
        assertThat(data.get("createdBy").asText()).isEqualTo(before.get("createdBy").asText());
        assertThat(instant(data.get("updatedAt"))).isEqualTo(instant(before.get("updatedAt")));
        assertThat(data.get("updatedBy").asText()).isEqualTo(before.get("updatedBy").asText());
    }

    // ---- retiring a published version -------------------------------------------------------------------------

    @Test
    void aPublishedVersionIsRetiredFromPublished() throws Exception {
        JsonNode before = getVersionOk(CONDITION, "1.0.0");

        JsonNode data = retired(CONDITION, "1.0.0", "pat");

        assertThat(data.get("status").asText()).isEqualTo("RETIRED");
        assertThat(data.get("retiredFrom").asText()).isEqualTo("PUBLISHED");
        // the publish stays on record
        assertThat(data.get("publishedBy").asText()).isEqualTo("publisher");
        assertThat(instant(data.get("publishedAt"))).isEqualTo(instant(before.get("publishedAt")));
        assertThat(instant(data.get("retiredAt"))).isAfterOrEqualTo(instant(data.get("publishedAt")));
        assertThat(instant(data.get("updatedAt"))).isEqualTo(instant(before.get("updatedAt")));
        assertThat(data.get("updatedBy").asText()).isEqualTo(before.get("updatedBy").asText());
    }

    @Test
    void aPublishedVersionKeepsItsDryRunWhenRetired() throws Exception {
        versionRepository.recordDryRun(
                versionRepository.findByRubricIdAndSemverAndDeletedFalse(CURRENCY_ONLY, "1.0.0").orElseThrow().getRubricVersionId(),
                RubricResultStatus.ACCEPTABLE_WITH_WARNINGS, OffsetDateTime.now());
        em.flush();
        em.clear();
        publish(CURRENCY_ONLY, "1.0.0");

        JsonNode data = retired(CURRENCY_ONLY, "1.0.0", "pat");

        assertThat(data.get("dryRunStatus").asText()).isEqualTo("ACCEPTABLE_WITH_WARNINGS");
        assertThat(data.has("dryRunCompletedAt")).isTrue();
    }

    // ---- what the response holds ------------------------------------------------------------------------------

    @Test
    void theResponseHoldsOnlyTheFieldsTheContractListsAndNoNulls() throws Exception {
        JsonNode data = publishedThenRetired(CURRENCY_ONLY, "1.0.0", "pat");

        List<String> allowed = List.of("rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver", "status",
                "description", "owner", "checksum", "dimensions", "applicableContext", "scoringPolicy", "createdAt",
                "createdBy", "updatedAt", "updatedBy", "publishedAt", "publishedBy", "retiredAt", "retiredBy",
                "retiredFrom", "dryRunCompletedAt", "dryRunStatus");
        List<String> names = new ArrayList<>();
        data.fieldNames().forEachRemaining(names::add);
        assertThat(names).isSubsetOf(allowed);
        assertThat(names).contains("rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver", "status",
                "description", "owner", "checksum", "dimensions", "scoringPolicy", "createdAt", "createdBy", "updatedAt",
                "updatedBy", "retiredAt", "retiredBy", "retiredFrom");
        data.fields().forEachRemaining(e -> assertThat(e.getValue().isNull()).as(e.getKey()).isFalse());
        assertThat(data.has("checkCount")).isFalse();
    }

    @Test
    void rubricTitleAndOwnerAreTheRubricsCurrentOnesAndCanDifferFromTheVersions() throws Exception {
        // the rubric took "Team A" from the last version saved (1.0.0); 2.0.0 is Team B's
        JsonNode data = publishedThenRetired(CONTRACT_EXAMPLE, "2.0.0", "pat");

        assertThat(data.get("rubricOwner").asText()).isEqualTo("Team A");
        assertThat(data.get("owner").asText()).isEqualTo("Team B");
        assertThat(data.get("rubricDescription").asText()).isEqualTo("Vitals Check");
    }

    @Test
    void aVersionWithNoTitleOrOwnerLeavesThemOut() throws Exception {
        JsonNode data = publishedThenRetired(UNTITLED, "1.0.0", "pat");

        assertThat(data.has("description")).isFalse();
        assertThat(data.has("owner")).isFalse();
        assertThat(data.get("rubricDescription").asText()).isEqualTo(UNTITLED);
        assertThat(data.has("rubricOwner")).isFalse();
    }

    // ---- what a retire does -----------------------------------------------------------------------------------

    @Test
    void aRetiredVersionReadsBackRetiredWithTheSameDetails() throws Exception {
        JsonNode data = retired(CONDITION, "1.0.0", "pat");

        JsonNode read = getVersionOk(CONDITION, "1.0.0");
        assertThat(read.get("status").asText()).isEqualTo("RETIRED");
        assertThat(read.get("retiredBy").asText()).isEqualTo("pat");
        assertThat(read.get("retiredFrom").asText()).isEqualTo("PUBLISHED");
        assertThat(instant(read.get("retiredAt"))).isEqualTo(instant(data.get("retiredAt")));
        assertThat(read.get("checksum").asText()).isEqualTo(data.get("checksum").asText());
    }

    @Test
    void aRetiredVersionIsFoundByTheStatusFilterAndNotUnderTheOldStatus() throws Exception {
        assertThat(allIds("{\"status\":[\"RETIRED\"]}")).doesNotContain(CURRENCY_ONLY);

        publishedThenRetired(CURRENCY_ONLY, "1.0.0", "pat");

        assertThat(allIds("{\"status\":[\"RETIRED\"]}")).contains(CURRENCY_ONLY);
        assertThat(allIds("{\"status\":[\"PUBLISHED\"]}")).doesNotContain(CURRENCY_ONLY);
        assertThat(allIds("{\"status\":[\"DRAFT\"]}")).doesNotContain(CURRENCY_ONLY);
        JsonNode version = rubric(searchOk("{\"search\":\"" + CURRENCY_ONLY + "\"}"), CURRENCY_ONLY).get("versions").get(0);
        assertThat(version.get("retiredFrom").asText()).isEqualTo("PUBLISHED");
    }

    @Test
    void retiringOneVersionLeavesTheRubricsOtherVersionsAlone() throws Exception {
        publishedThenRetired(SEMVER_ORDER, "1.2.0", "pat");

        assertThat(versions(searchOk("{\"search\":\"" + SEMVER_ORDER + "\"}"), SEMVER_ORDER))
                .containsExactlyInAnyOrder("2.0.0:DRAFT", "1.10.0:DRAFT", "1.9.0:DRAFT", "1.2.0:RETIRED");
    }

    @Test
    void aRetireIsRecordedInTheLifecycleLog() throws Exception {
        JsonNode data = publishedThenRetired(CURRENCY_ONLY, "1.0.0", "pat");

        List<RubricLifecycleEvent> events = eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY);
        assertThat(events).extracting(RubricLifecycleEvent::getAction).containsExactlyInAnyOrder(
                RubricLifecycleAction.REGISTERED, RubricLifecycleAction.PUBLISHED, RubricLifecycleAction.RETIRED);
        RubricLifecycleEvent event = events.stream()
                .filter(e -> e.getAction() == RubricLifecycleAction.RETIRED).findFirst().orElseThrow();
        assertThat(event.getActor()).isEqualTo("pat");
        assertThat(event.getSemver()).isEqualTo("1.0.0");
        assertThat(event.getChecksum()).isEqualTo(data.get("checksum").asText());
    }

    @Test
    void aRetiredVersionCannotBeSavedOverDeletedOrPublished() throws Exception {
        publishedThenRetired(CURRENCY_ONLY, "1.0.0", "pat");

        problem(mvc.perform(post(BASE + "/" + CURRENCY_ONLY + "/versions").contentType(MediaType.APPLICATION_JSON)
                .content(json(synthetic(CURRENCY_ONLY, "1.0.0", "Changed", "cur-owner", "CURRENCY")))).andReturn(), 409);
        problem(mvc.perform(delete(BASE + "/" + CURRENCY_ONLY + "/versions/1.0.0")).andReturn(), 409);
        problem(mvc.perform(post(BASE + "/" + CURRENCY_ONLY + "/versions/1.0.0/$publish")).andReturn(), 409);
        assertThat(getVersionOk(CURRENCY_ONLY, "1.0.0").get("description").asText()).isEqualTo("Currency Only");
    }

    // ---- the semver in the path -------------------------------------------------------------------------------

    @ParameterizedTest(name = "semver {0} is read as 1.9.0")
    @ValueSource(strings = {"1.9.0", "01.9.0", "1.09.0", "01.09.00"})
    void aLeadingZeroSemverIsReadWithoutIt(String semver) throws Exception {
        publish(SEMVER_ORDER, "1.9.0");
        JsonNode data = retired(SEMVER_ORDER, semver, "pat");

        assertThat(data.get("semver").asText()).isEqualTo("1.9.0");
        assertThat(getVersionOk(SEMVER_ORDER, "1.9.0").get("status").asText()).isEqualTo("RETIRED");
    }

    // ---- 404 --------------------------------------------------------------------------------------------------

    @Test
    void anUnknownRubricIs404() throws Exception {
        JsonNode p = problem(retireRaw("no-such-rubric", "1.0.0", "pat"), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: no-such-rubric 1.0.0");
    }

    @Test
    void anUnknownVersionOfAKnownRubricIs404() throws Exception {
        JsonNode p = problem(retireRaw(CURRENCY_ONLY, "9.9.9", "pat"), 404);

        assertThat(p.get("detail").asText()).isEqualTo("Rubric version not found: " + CURRENCY_ONLY + " 9.9.9");
    }

    @ParameterizedTest(name = "semver {0} is not a version")
    @ValueSource(strings = {"abc", "1.0", "1.0.0.0", "1.0.0-beta", "v1.0.0"})
    void aSemverThatIsNotAVersionIs404(String semver) throws Exception {
        problem(retireRaw(CURRENCY_ONLY, semver, "pat"), 404);
    }

    @Test
    void aNotFoundRetireChangesNothing() throws Exception {
        problem(retireRaw(CURRENCY_ONLY, "9.9.9", "pat"), 404);

        assertThat(getVersionOk(CURRENCY_ONLY, "1.0.0").get("status").asText()).isEqualTo("DRAFT");
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY)).hasSize(1);
    }

    // ---- 409 --------------------------------------------------------------------------------------------------

    @Test
    void retiringARetiredVersionIs409() throws Exception {
        JsonNode p = problem(retireRaw(VITALS, "1.0.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot retire " + VITALS + " v1.0.0: status is RETIRED");
    }

    @Test
    void retiringAnAbandonedDraftThatIsAlreadyRetiredIs409() throws Exception {
        problem(retireRaw(CONDITION, "1.1.0", "pat"), 409);
    }

    @Test
    void retiringTwiceIs409AndKeepsTheFirstRetire() throws Exception {
        JsonNode first = publishedThenRetired(CURRENCY_ONLY, "1.0.0", "first");

        JsonNode p = problem(retireRaw(CURRENCY_ONLY, "1.0.0", "second"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot retire " + CURRENCY_ONLY + " v1.0.0: status is RETIRED");
        JsonNode read = getVersionOk(CURRENCY_ONLY, "1.0.0");
        assertThat(read.get("retiredBy").asText()).isEqualTo("first");
        assertThat(instant(read.get("retiredAt"))).isEqualTo(instant(first.get("retiredAt")));
        assertThat(eventRepository.findByRubricIdOrderByOccurredAtDesc(CURRENCY_ONLY)).extracting(
                RubricLifecycleEvent::getAction).containsOnlyOnce(RubricLifecycleAction.RETIRED);
    }

    @Test
    void aRefusedRetireChangesNothingOnTheVersion() throws Exception {
        JsonNode before = getVersionOk(VITALS, "1.0.0");

        problem(retireRaw(VITALS, "1.0.0", "pat"), 409);

        assertThat(getVersionOk(VITALS, "1.0.0")).isEqualTo(before);
    }

    // ---- the pipeline guard -----------------------------------------------------------------------------------

    private static final String PIPELINE_MESSAGE = "Cannot retire %s v%s: it is the only published version of the "
            + "rubric the reporting pipeline validates against, and retiring it would leave validation nothing to run. "
            + "Publish another version first";

    @Test
    void theOnlyPublishedVersionOfThePipelineRubricIs409() throws Exception {
        pipelineConfig.setEnabled(true);
        pipelineConfig.setRubricId(ENCOUNTER);

        JsonNode p = problem(retireRaw(ENCOUNTER, "1.1.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo(PIPELINE_MESSAGE.formatted(ENCOUNTER, "1.1.0"));
        assertThat(getVersionOk(ENCOUNTER, "1.1.0").get("status").asText()).isEqualTo("PUBLISHED");
    }

    @Test
    void thePipelineRubricMayLoseOnePublishedVersionWhileAnotherRemains() throws Exception {
        pipelineConfig.setEnabled(true);
        pipelineConfig.setRubricId(VITALS);
        // vitals 2.0.0 is published; publish a second one
        save(VITALS, json(variant(SAMPLE_TREE.get(VITALS), "3.0.0", "Vitals Three", "team-a", null)),
                MediaType.APPLICATION_JSON, "loader");
        publish(VITALS, "3.0.0");

        retired(VITALS, "2.0.0", "pat");

        // ...but not the last one left
        problem(retireRaw(VITALS, "3.0.0", "pat"), 409);
    }

    @Test
    void theGuardIsOffWhileThePipelineDoesNotDecideOnTheRubric() throws Exception {
        pipelineConfig.setEnabled(false);
        pipelineConfig.setRubricId(ENCOUNTER);

        retired(ENCOUNTER, "1.1.0", "pat");
    }

    @Test
    void theGuardOnlyProtectsThePipelineRubric() throws Exception {
        pipelineConfig.setEnabled(true);
        pipelineConfig.setRubricId(ENCOUNTER);

        // condition's only published version is not the pipeline's
        retired(CONDITION, "1.0.0", "pat");
    }

    @Test
    void aDraftOfThePipelineRubricIsRefusedAsAnyDraft() throws Exception {
        pipelineConfig.setEnabled(true);
        pipelineConfig.setRubricId(VITALS);

        // 2.1.0 is a draft: that is what is wrong, not the pipeline
        JsonNode p = problem(retireRaw(VITALS, "2.1.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot retire " + VITALS
                + " v2.1.0: status is DRAFT; only a PUBLISHED version can be retired, delete a draft instead");
        assertThat(getVersionOk(VITALS, "2.1.0").get("status").asText()).isEqualTo("DRAFT");
    }

    @Test
    void theStatusIsCheckedBeforeThePipelineGuard() throws Exception {
        pipelineConfig.setEnabled(true);
        pipelineConfig.setRubricId(VITALS);

        // vitals 1.0.0 is already retired: that is what is wrong, not the pipeline
        JsonNode p = problem(retireRaw(VITALS, "1.0.0", "pat"), 409);

        assertThat(p.get("detail").asText()).isEqualTo("Cannot retire " + VITALS + " v1.0.0: status is RETIRED");
    }

    // ---- the problem body -------------------------------------------------------------------------------------

    @Test
    void anErrorIsAProblemDetailNamingThePath() throws Exception {
        MvcResult r = retireRaw(VITALS, "1.0.0", "pat");

        JsonNode p = problem(r, 409);
        assertThat(p.get("instance").asText()).isEqualTo(BASE + "/" + VITALS + "/versions/1.0.0/$retire");
        assertThat(r.getResponse().getContentType()).contains("json");
    }
}
