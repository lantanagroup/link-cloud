package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.node.ObjectNode;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.utils.StoredDefinitions;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.MethodSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.context.annotation.Import;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.request.MockHttpServletRequestBuilder;

import java.security.MessageDigest;
import java.nio.charset.StandardCharsets;
import java.time.OffsetDateTime;
import java.util.HexFormat;
import java.util.ArrayList;
import java.util.List;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;

/**
 * {@code POST /rubrics/{rubricId}/versions}, checked against the contract on the sample rubrics: what a create and
 * a replace of a draft return, how {@code createdBy}, {@code updatedAt} and {@code updatedBy} move, the dry run, the
 * {@code If-Match} and {@code If-None-Match} preconditions, and every 400, 409, 412 and 415.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricSaveVersionSampleDataTest extends RubricSampleDataTestBase {

    private static final MediaType TEXT_YAML = MediaType.parseMediaType("text/yaml");
    private static final MediaType X_YAML = MediaType.parseMediaType("application/x-yaml");

    static Stream<String> sampleIds() {
        return SAMPLE_IDS.stream().filter(id -> !id.equals(CONDITION) && !id.equals(ENCOUNTER) && !id.equals(VITALS));
    }

    // ---- calls ------------------------------------------------------------------------------------------------

    private MvcResult put(String rubricId, String body, MediaType type, String actor, String ifMatch,
                          String ifNoneMatch) throws Exception {
        MockHttpServletRequestBuilder req = post(BASE + "/" + rubricId + "/versions").contentType(type).content(body)
                .principal(() -> actor);
        if (ifMatch != null) req.header("If-Match", ifMatch);
        if (ifNoneMatch != null) req.header("If-None-Match", ifNoneMatch);
        return mvc.perform(req).andReturn();
    }

    private MvcResult put(String rubricId, JsonNode body, String actor) throws Exception {
        return put(rubricId, body.toString(), MediaType.APPLICATION_JSON, actor, null, null);
    }

    private static JsonNode body(MvcResult r) throws Exception {
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
    }

    // A save: 201 when it created the version, 200 when it replaced a draft already there.
    private JsonNode created(MvcResult r) throws Exception {
        int status = r.getResponse().getStatus();
        assertThat(status).as(r.getResponse().getContentAsString()).isIn(200, 201);
        JsonNode envelope = body(r);
        assertThat(envelope.get("message").asText())
                .isEqualTo(status == 201 ? "Rubric version registered" : "Rubric version draft replaced");
        return envelope.get("data");
    }

    private JsonNode problem(MvcResult r, int status) throws Exception {
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(status);
        JsonNode p = body(r);
        assertThat(p.fieldNames()).toIterable().contains("type", "title", "status", "detail", "instance");
        assertThat(p.get("status").asInt()).isEqualTo(status);
        return p;
    }

    private static ObjectNode sample(String id) {
        return SAMPLE_TREE.get(id).deepCopy();
    }

    private static OffsetDateTime time(JsonNode n) {
        return OffsetDateTime.parse(n.asText());
    }

    private void setDryRun(String rubricId, String semver, String status) {
        em.flush();
        em.createNativeQuery("update rubric_version set dry_run_completed_at = ?1, dry_run_status = ?2 "
                        + "where rubric_id = ?3 and semver = ?4")
                .setParameter(1, OffsetDateTime.now()).setParameter(2, status)
                .setParameter(3, rubricId).setParameter(4, semver).executeUpdate();
        em.clear();
    }

    // ================================================================================================================
    // creating a version
    // ================================================================================================================

    @ParameterizedTest(name = "a new version of sample {0} is created with the contract response")
    @MethodSource("sampleIds")
    void createdVersionHasTheContractResponse(String id) throws Exception {
        ObjectNode next = sample(id);
        next.put("semver", "9.0.0");
        MvcResult r = put(id, next, "creator");
        JsonNode d = created(r);

        assertThat(r.getResponse().getHeader("Location")).endsWith("/" + id + "/versions/9.0.0");
        assertThat(d.get("rubricVersionId").asLong()).isPositive();
        assertThat(d.get("rubricId").asText()).isEqualTo(id);
        assertThat(d.get("rubricDescription").asText()).isEqualTo(next.get("description").asText());
        assertThat(d.get("rubricOwner").asText()).isEqualTo(next.get("owner").asText());
        assertThat(d.get("semver").asText()).isEqualTo("9.0.0");
        assertThat(d.get("status").asText()).isEqualTo("DRAFT");
        assertThat(d.get("description").asText()).isEqualTo(next.get("description").asText());
        assertThat(d.get("owner").asText()).isEqualTo(next.get("owner").asText());
        assertThat(d.get("checksum").asText()).matches("[0-9a-f]{64}");
        assertThat(d.get("dimensions")).isEqualTo(next.get("dimensions"));
        assertThat(d.get("scoringPolicy").get("type").asText()).isEqualTo(next.get("scoringPolicy").get("type").asText());
        assertThat(d.get("scoringPolicy").get("rollup").asText()).isEqualTo(next.get("scoringPolicy").get("rollup").asText());
        assertThat(d.get("createdBy").asText()).isEqualTo("creator");
        assertThat(d.get("updatedBy").asText()).isEqualTo("creator");
        assertThat(d.get("updatedAt")).isEqualTo(d.get("createdAt"));
        assertThat(time(d.get("createdAt"))).isNotNull();
    }

    @Test
    void createdVersionHasExactlyTheContractFieldsInOrder() throws Exception {
        ObjectNode next = sample(DEVICE);
        next.put("semver", "9.0.0");
        List<String> names = new ArrayList<>();
        created(put(DEVICE, next, "creator")).fieldNames().forEachRemaining(names::add);
        assertThat(names).containsExactly("rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver",
                "status", "description", "owner", "checksum", "dimensions", "scoringPolicy", "createdAt", "createdBy",
                "updatedAt", "updatedBy");
    }

    @Test
    void aDraftResponseNeverCarriesPublishRetireOrDryRunFields() throws Exception {
        ObjectNode next = sample(DEVICE);
        next.put("semver", "9.0.0");
        JsonNode d = created(put(DEVICE, next, "creator"));
        assertThat(d.fieldNames()).toIterable().doesNotContain("publishedAt", "publishedBy", "retiredAt", "retiredBy",
                "retiredFrom", "dryRunCompletedAt", "dryRunStatus", "checkCount", "definition", "applicableContext");
    }

    @Test
    void applicableContextIsReturnedWhenSent() throws Exception {
        ObjectNode next = sample(DEVICE);
        next.put("semver", "9.0.0");
        next.putObject("applicableContext").putArray("fhirResources").add("Device");
        JsonNode d = created(put(DEVICE, next, "creator"));
        assertThat(d.get("applicableContext").get("fhirResources").get(0).asText()).isEqualTo("Device");
    }

    @Test
    void theRubricTitleAndOwnerInTheResponseAreTheOnesJustSentEvenWhenAnOlderVersionIsSaved() throws Exception {
        // vitals already has 2.1.0 ("Vitals Next"); saving an older 0.5.0 makes the rubric take that title
        ObjectNode older = sample(VITALS);
        older.put("semver", "0.5.0").put("description", "Old vitals").put("owner", "old-owner");
        JsonNode d = created(put(VITALS, older, "creator"));
        assertThat(d.get("rubricDescription").asText()).isEqualTo("Old vitals");
        assertThat(d.get("rubricOwner").asText()).isEqualTo("old-owner");
        assertThat(d.get("description").asText()).isEqualTo("Old vitals");
        // and the get-version and search endpoints agree (search finds the rubric by its new owner; titles are not
        // searched)
        assertThat(getVersionOk(VITALS, "2.0.0").get("rubricDescription").asText()).isEqualTo("Old vitals");
        assertThat(rubricOf(searchOk("{\"search\":\"old-owner\"}"), VITALS).get("rubricDescription").asText())
                .isEqualTo("Old vitals");
    }

    private static JsonNode rubricOf(JsonNode data, String id) {
        for (JsonNode c : data.get("content")) {
            if (c.get("rubricId").asText().equals(id)) return c;
        }
        throw new AssertionError(id);
    }

    @Test
    void aVersionWithNoTitleOrOwnerLeavesThemOutAndTheRubricTitleIsItsId() throws Exception {
        JsonNode d = created(put("fresh-rubric", synthetic("fresh-rubric", "1.0.0", null, null, "CONFORMANCE"), "creator"));
        assertThat(d.has("description")).isFalse();
        assertThat(d.has("owner")).isFalse();
        assertThat(d.has("rubricOwner")).isFalse();
        assertThat(d.get("rubricDescription").asText()).isEqualTo("fresh-rubric");
    }

    @Test
    void aBrandNewRubricIsCreated() throws Exception {
        JsonNode d = created(put("brand-new", synthetic("brand-new", "1.0.0", "Brand new", "me", "CURRENCY"), "creator"));
        assertThat(d.get("rubricDescription").asText()).isEqualTo("Brand new");
        assertThat(searchOk("{\"search\":\"brand-new\"}").get("totalElements").asInt()).isEqualTo(1);
        assertThat(getVersionOk("brand-new", "1.0.0").get("checksum")).isEqualTo(d.get("checksum"));
    }

    @Test
    void specialCharactersAndUnicodeSurviveTheRoundTrip() throws Exception {
        JsonNode d = created(put("special-two", synthetic("special-two", "1.0.0", "100% “quoted” — 日本語", "O'Brien & Zoë",
                "CONFORMANCE"), "creator"));
        assertThat(d.get("description").asText()).isEqualTo("100% “quoted” — 日本語");
        assertThat(d.get("owner").asText()).isEqualTo("O'Brien & Zoë");
    }

    @Test
    void leadingZeroSemverIsStoredCanonicalAndLocationAgrees() throws Exception {
        ObjectNode next = sample(DEVICE);
        next.put("semver", "09.00.01");
        MvcResult r = put(DEVICE, next, "creator");
        JsonNode d = created(r);
        assertThat(d.get("semver").asText()).isEqualTo("9.0.1");
        assertThat(r.getResponse().getHeader("Location")).endsWith("/versions/9.0.1");
        assertThat(getVersionOk(DEVICE, "9.0.1").get("semver").asText()).isEqualTo("9.0.1");
    }

    @Test
    void omittedEnabledDefaultsToTrue() throws Exception {
        ObjectNode next = synthetic("enabled-default", "1.0.0", "t", "o", "CONFORMANCE");
        ((ObjectNode) next.get("checks").get(0)).remove("enabled");
        created(put("enabled-default", next, "creator"));
        assertThat(getVersionOk("enabled-default", "1.0.0").get("definition").get("checks").get(0).get("enabled").asBoolean())
                .isTrue();
    }

    @Test
    void theSavedVersionReadsBackThroughE6AsSent() throws Exception {
        ObjectNode next = sample(DEVICE);
        next.put("semver", "9.0.0");
        JsonNode d = created(put(DEVICE, next, "creator"));
        JsonNode read = getVersionOk(DEVICE, "9.0.0");
        assertThat(read.get("checksum")).isEqualTo(d.get("checksum"));
        assertThat(read.get("rubricVersionId")).isEqualTo(d.get("rubricVersionId"));
        assertThat(read.get("createdBy")).isEqualTo(d.get("createdBy"));
        assertThat(read.get("updatedAt")).isEqualTo(d.get("updatedAt"));
        assertThat(read.get("definition").get("checks")).hasSameSizeAs(next.get("checks"));
    }

    // ---- content types ---------------------------------------------------------------------------------------

    @ParameterizedTest(name = "YAML as {0} is accepted")
    @ValueSource(strings = {"application/yaml", "application/x-yaml", "text/yaml"})
    void yamlContentTypesAreAccepted(String type) throws Exception {
        String yaml = SAMPLE_TEXT.get("ach-monthly-device-comprehensive.yaml").replaceFirst("(?m)^semver: .*$", "semver: 9.1.0");
        created(put(DEVICE, yaml, MediaType.parseMediaType(type), "creator", null, null));
        assertThat(getVersionOk(DEVICE, "9.1.0").get("description").asText()).isEqualTo("ACH Monthly Device — Comprehensive");
    }

    @Test
    void yamlAndJsonOfTheSameDefinitionHaveTheSameChecksum() throws Exception {
        ObjectNode asJson = sample(DEVICE);
        asJson.put("semver", "9.2.0");
        JsonNode viaJson = created(put(DEVICE, asJson, "creator"));
        String yaml = SAMPLE_TEXT.get("ach-monthly-device-comprehensive.yaml").replaceFirst("(?m)^semver: .*$", "semver: 9.2.0");
        JsonNode viaYaml = created(put(DEVICE, yaml, YAML, "creator", null, null));
        assertThat(viaYaml.get("checksum")).isEqualTo(viaJson.get("checksum"));
        assertThat(viaYaml.get("updatedAt")).isEqualTo(viaJson.get("updatedAt"));
    }

    @ParameterizedTest(name = "content type {0} is a 415")
    @ValueSource(strings = {"text/plain", "application/xml", "application/octet-stream"})
    void otherContentTypesAre415(String type) throws Exception {
        MvcResult r = put(DEVICE, "{}", MediaType.parseMediaType(type), "creator", null, null);
        assertThat(r.getResponse().getStatus()).isEqualTo(415);
    }

    // ================================================================================================================
    // replacing a draft
    // ================================================================================================================

    @ParameterizedTest(name = "sample {0} saved again unchanged keeps updatedAt, updatedBy and createdBy")
    @MethodSource("sampleIds")
    void savingTheSameDefinitionAgainChangesNothingVisible(String id) throws Exception {
        String semver = SAMPLE_TREE.get(id).get("semver").asText();
        JsonNode before = getVersionOk(id, semver);
        String fileName = SAMPLE_TEXT.keySet().stream().filter(n -> n.startsWith(id)).findFirst().orElseThrow();
        JsonNode d = created(put(id, SAMPLE_TEXT.get(fileName), YAML, "someone-else", null, null));
        assertThat(d.get("checksum")).isEqualTo(before.get("checksum"));
        assertThat(d.get("rubricVersionId")).isEqualTo(before.get("rubricVersionId"));
        assertThat(d.get("createdBy").asText()).isEqualTo("loader");
        assertThat(d.get("updatedBy").asText()).isEqualTo("loader");
        assertThat(d.get("updatedAt")).isEqualTo(before.get("updatedAt"));
        assertThat(d.get("createdAt")).isEqualTo(before.get("createdAt"));
    }

    @Test
    void savingAChangedDefinitionMovesUpdatedAtAndUpdatedByButNotCreatedByOrCreatedAt() throws Exception {
        setUpdatedAt(DEVICE, "1.0.0", "2001-01-01T00:00:00Z");
        JsonNode before = getVersionOk(DEVICE, "1.0.0");
        ObjectNode changed = sample(DEVICE);
        changed.put("description", "A new title");
        JsonNode d = created(put(DEVICE, changed, "editor"));
        assertThat(d.get("checksum")).isNotEqualTo(before.get("checksum"));
        assertThat(d.get("createdBy").asText()).isEqualTo("loader");
        assertThat(d.get("createdAt")).isEqualTo(before.get("createdAt"));
        assertThat(d.get("updatedBy").asText()).isEqualTo("editor");
        assertThat(time(d.get("updatedAt")).getYear()).isGreaterThan(2001);
        assertThat(d.get("description").asText()).isEqualTo("A new title");
        assertThat(d.get("rubricDescription").asText()).isEqualTo("A new title");
        assertThat(d.get("rubricVersionId")).isEqualTo(before.get("rubricVersionId"));
    }

    @Test
    void changingOnlyTheOwnerIsAChange() throws Exception {
        ObjectNode changed = sample(DEVICE);
        changed.put("owner", "new-owner");
        JsonNode d = created(put(DEVICE, changed, "editor"));
        assertThat(d.get("owner").asText()).isEqualTo("new-owner");
        assertThat(d.get("updatedBy").asText()).isEqualTo("editor");
    }

    @Test
    void theTimestampsInACreateResponseAreTheOnesALaterReadShows() throws Exception {
        JsonNode d = created(put("stamped", synthetic("stamped", "1.0.0", "Stamped", "me", "CONFORMANCE"), "creator"));
        JsonNode read = getVersionOk("stamped", "1.0.0");
        assertThat(d.get("createdAt")).isEqualTo(read.get("createdAt"));
        assertThat(d.get("updatedAt")).isEqualTo(read.get("updatedAt"));
    }

    @Test
    void theUpdatedAtInAReplaceResponseIsTheOneALaterReadShows() throws Exception {
        JsonNode d = created(put(DEVICE, synthetic(DEVICE, "1.0.0", "Tiny", "o", "CONFORMANCE"), "editor"));
        assertThat(d.get("updatedAt")).isEqualTo(getVersionOk(DEVICE, "1.0.0").get("updatedAt"));
    }

    @Test
    void changingOnlyOneCheckParameterIsAChange() throws Exception {
        JsonNode before = getVersionOk(DEVICE, "1.0.0");
        ObjectNode changed = sample(DEVICE);
        for (JsonNode c : changed.get("checks")) {
            if (c.has("parameters") && c.get("parameters").has("failureMessage")) {
                ((ObjectNode) c.get("parameters")).put("failureMessage", "A different message");
                break;
            }
        }
        JsonNode d = created(put(DEVICE, changed, "editor"));
        assertThat(d.get("checksum")).isNotEqualTo(before.get("checksum"));
        assertThat(d.get("updatedBy").asText()).isEqualTo("editor");
    }

    @Test
    void replacingADraftReplacesItsChecks() throws Exception {
        ObjectNode changed = synthetic(DEVICE, "1.0.0", "Tiny", "o", "CONFORMANCE");
        created(put(DEVICE, changed, "editor"));
        JsonNode read = getVersionOk(DEVICE, "1.0.0");
        assertThat(read.get("definition").get("checks")).hasSize(1);
        assertThat(read.get("definition").get("dimensions").toString()).isEqualTo("[\"CONFORMANCE\"]");
    }

    @Test
    void anUnchangedSaveKeepsTheDryRunInTheResponse() throws Exception {
        setDryRun(DEVICE, "1.0.0", "ACCEPTABLE_WITH_WARNINGS");
        JsonNode d = created(put(DEVICE, sample(DEVICE), "someone-else"));
        assertThat(d.get("dryRunStatus").asText()).isEqualTo("ACCEPTABLE_WITH_WARNINGS");
        assertThat(d.has("dryRunCompletedAt")).isTrue();
    }

    @ParameterizedTest(name = "a changed save clears a {0} dry run")
    @ValueSource(strings = {"ACCEPTABLE", "ACCEPTABLE_WITH_WARNINGS", "UNACCEPTABLE", "INCONCLUSIVE"})
    void aChangedSaveClearsTheDryRun(String status) throws Exception {
        setDryRun(DEVICE, "1.0.0", status);
        ObjectNode changed = sample(DEVICE);
        changed.put("description", "Changed " + status);
        JsonNode d = created(put(DEVICE, changed, "editor"));
        assertThat(d.has("dryRunStatus")).isFalse();
        assertThat(d.has("dryRunCompletedAt")).isFalse();
        assertThat(getVersionOk(DEVICE, "1.0.0").has("dryRunStatus")).isFalse();
    }

    @Test
    void theChecksumFromE6WorksAsIfMatchOnTheNextSave() throws Exception {
        String checksum = getVersionOk(DEVICE, "1.0.0").get("checksum").asText();
        ObjectNode changed = sample(DEVICE);
        changed.put("description", "Second edit");
        JsonNode d = created(put(DEVICE, changed.toString(), MediaType.APPLICATION_JSON, "editor", checksum, null));
        // the checksum moved, so the old one no longer works
        MvcResult stale = put(DEVICE, changed.toString(), MediaType.APPLICATION_JSON, "editor", checksum, null);
        problem(stale, 412);
        // and the new one does
        created(put(DEVICE, changed.toString(), MediaType.APPLICATION_JSON, "editor", d.get("checksum").asText(), null));
    }

    // ================================================================================================================
    // preconditions
    // ================================================================================================================

    @ParameterizedTest(name = "If-Match written as {0} is accepted")
    @ValueSource(strings = {"%s", "\"%s\"", "W/\"%s\"", "W/%s", " %s "})
    void ifMatchAcceptsBareQuotedAndWeakChecksums(String form) throws Exception {
        String checksum = getVersionOk(DEVICE, "1.0.0").get("checksum").asText();
        created(put(DEVICE, sample(DEVICE).toString(), MediaType.APPLICATION_JSON, "e", form.formatted(checksum), null));
    }

    @Test
    void ifMatchStarMeansNoPrecondition() throws Exception {
        created(put(DEVICE, sample(DEVICE).toString(), MediaType.APPLICATION_JSON, "e", "*", null));
    }

    @Test
    void ifMatchWithAnotherChecksumIs412() throws Exception {
        JsonNode p = problem(put(DEVICE, sample(DEVICE).toString(), MediaType.APPLICATION_JSON, "e",
                "\"0000000000000000000000000000000000000000000000000000000000000000\"", null), 412);
        assertThat(p.get("detail").asText()).isNotBlank();
    }

    @Test
    void ifMatchOnADraftThatDoesNotExistIs412() throws Exception {
        ObjectNode next = sample(DEVICE);
        next.put("semver", "9.9.9");
        problem(put(DEVICE, next.toString(), MediaType.APPLICATION_JSON, "e", "\"abc\"", null), 412);
        assertThat(getVersionRaw(DEVICE, "9.9.9").getResponse().getStatus()).isEqualTo(404);
    }

    @Test
    void aRefusedSaveChangesNothing() throws Exception {
        JsonNode before = getVersionOk(DEVICE, "1.0.0");
        ObjectNode changed = sample(DEVICE);
        changed.put("description", "Should not be saved");
        problem(put(DEVICE, changed.toString(), MediaType.APPLICATION_JSON, "e", "\"nope\"", null), 412);
        assertThat(getVersionOk(DEVICE, "1.0.0")).isEqualTo(before);
        assertThat(rubricRepository.findById(DEVICE).orElseThrow().getTitle()).isEqualTo(before.get("rubricDescription").asText());
    }

    @Test
    void ifNoneMatchStarCreatesANewVersion() throws Exception {
        ObjectNode next = sample(DEVICE);
        next.put("semver", "9.3.0");
        created(put(DEVICE, next.toString(), MediaType.APPLICATION_JSON, "e", null, "*"));
    }

    @Test
    void ifNoneMatchStarOnAnExistingDraftIs412() throws Exception {
        problem(put(DEVICE, sample(DEVICE).toString(), MediaType.APPLICATION_JSON, "e", null, "*"), 412);
    }

    @Test
    void ifNoneMatchStarOnAnExistingDraftDoesNotChangeIt() throws Exception {
        JsonNode before = getVersionOk(DEVICE, "1.0.0");
        ObjectNode changed = sample(DEVICE);
        changed.put("description", "Should not be saved");
        problem(put(DEVICE, changed.toString(), MediaType.APPLICATION_JSON, "e", null, "*"), 412);
        assertThat(getVersionOk(DEVICE, "1.0.0")).isEqualTo(before);
    }

    @Test
    void ifNoneMatchWithAnythingButStarIsNoPrecondition() throws Exception {
        created(put(DEVICE, sample(DEVICE).toString(), MediaType.APPLICATION_JSON, "e", null, "\"abc\""));
    }

    // ================================================================================================================
    // published and retired versions are immutable
    // ================================================================================================================

    @Test
    void savingAPublishedVersionIs409WithTheContractMessage() throws Exception {
        JsonNode p = problem(put(ENCOUNTER, sample(ENCOUNTER), "e"), 409);
        assertThat(p.get("detail").asText()).isEqualTo(
                "Rubric " + ENCOUNTER + " v1.1.0 is PUBLISHED and its definition is immutable; bump the version instead");
    }

    @Test
    void savingARetiredVersionIs409WithTheContractMessage() throws Exception {
        ObjectNode retired = sample(VITALS);
        retired.put("semver", "1.0.0");
        JsonNode p = problem(put(VITALS, retired, "e"), 409);
        assertThat(p.get("detail").asText()).isEqualTo(
                "Rubric " + VITALS + " v1.0.0 is RETIRED and its definition is immutable; bump the version instead");
    }

    @Test
    void theConflictIsReturnedWhateverPreconditionHeaderIsSent() throws Exception {
        for (String[] headers : new String[][]{{null, null}, {"*", null}, {"\"abc\"", null}, {null, "*"}}) {
            problem(put(ENCOUNTER, sample(ENCOUNTER).toString(), MediaType.APPLICATION_JSON, "e", headers[0], headers[1]), 409);
        }
    }

    @Test
    void aRefusedSaveOfAPublishedVersionChangesNothing() throws Exception {
        JsonNode before = getVersionOk(ENCOUNTER, "1.1.0");
        ObjectNode changed = sample(ENCOUNTER);
        changed.put("description", "Should not be saved");
        problem(put(ENCOUNTER, changed, "e"), 409);
        assertThat(getVersionOk(ENCOUNTER, "1.1.0")).isEqualTo(before);
    }

    @Test
    void theLeadingZeroFormOfAPublishedSemverIsAlsoRefused() throws Exception {
        ObjectNode same = sample(ENCOUNTER);
        same.put("semver", "01.01.00");
        problem(put(ENCOUNTER, same, "e"), 409);
    }

    @Test
    void aNewSemverOfARubricWithPublishedVersionsIsFine() throws Exception {
        ObjectNode next = sample(ENCOUNTER);
        next.put("semver", "1.2.0");
        assertThat(created(put(ENCOUNTER, next, "e")).get("status").asText()).isEqualTo("DRAFT");
    }

    // ================================================================================================================
    // 400
    // ================================================================================================================

    @Test
    void pathIdThatDiffersFromTheBodyIdIs400() throws Exception {
        JsonNode p = problem(put("another-rubric", sample(DEVICE), "e"), 400);
        assertThat(p.get("errors").toString()).contains("does not match path id");
    }

    @ParameterizedTest(name = "semver {0} is a 400")
    @ValueSource(strings = {"0.0.0", "00.00.00", "1.0", "1", "1.0.0-beta", "1.0.0+build", "v1.0.0", "a.b.c", "1.0.0.0",
            "-1.0.0", "", " "})
    void invalidSemverIs400(String semver) throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.put("semver", semver);
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void semverOf33CharactersIs400AndOf32IsFine() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.put("semver", "1.0." + "0".repeat(28) + "1"); // 33 characters
        assertThat(problem(put(DEVICE, bad, "e"), 400).get("errors").toString()).contains("semver");
        ObjectNode ok = sample(DEVICE);
        ok.put("semver", "1.0." + "0".repeat(27) + "1"); // 32 characters, the same as 1.0.1
        created(put(DEVICE, ok, "e"));
    }

    @ParameterizedTest(name = "id {0} is a 400")
    @ValueSource(strings = {"AB", "ab", "Has-Upper", "under_score", "-leading", "trailing-", "double--dash", "a b c",
            "dots..two"})
    void invalidIdIs400(String id) throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.put("id", id);
        problem(put(id, bad, "e"), 400);
    }

    @Test
    void idOf128IsFineAnd129Is400() throws Exception {
        String ok = "a".repeat(128);
        created(put(ok, synthetic(ok, "1.0.0", "t", "o", "CONFORMANCE"), "e"));
        String bad = "a".repeat(129);
        problem(put(bad, synthetic(bad, "1.0.0", "t", "o", "CONFORMANCE"), "e"), 400);
    }

    @Test
    void titleOf600IsFineAnd601Is400() throws Exception {
        ObjectNode ok = sample(DEVICE);
        ok.put("semver", "9.4.0").put("description", "t".repeat(600));
        JsonNode d = created(put(DEVICE, ok, "e"));
        // stored whole, in the version and in the rubric
        assertThat(d.get("description").asText()).hasSize(600);
        assertThat(rubricRepository.findById(DEVICE).orElseThrow().getTitle()).hasSize(600);
        ObjectNode bad = sample(DEVICE);
        bad.put("semver", "9.4.1").put("description", "t".repeat(601));
        assertThat(problem(put(DEVICE, bad, "e"), 400).get("errors").toString())
                .contains("description: size must be between 0 and 600");
    }

    @Test
    void aTitleOfSeveralLinesIsStoredWithEachBreakAsNewlineAndItsEndsTrimmed() throws Exception {
        ObjectNode body = sample(DEVICE);
        body.put("semver", "9.4.2").put("description", "  Checks devices.\r\nRuns nightly.\rOwned by QA.\n ")
                .put("owner", " qa\r\n");
        JsonNode d = created(put(DEVICE, body, "e"));

        assertThat(d.get("description").asText()).isEqualTo("Checks devices.\nRuns nightly.\nOwned by QA.");
        assertThat(d.get("rubricDescription").asText()).isEqualTo("Checks devices.\nRuns nightly.\nOwned by QA.");
        assertThat(d.get("owner").asText()).isEqualTo("qa");
        assertThat(getVersionOk(DEVICE, "9.4.2").get("description").asText())
                .isEqualTo("Checks devices.\nRuns nightly.\nOwned by QA.");
    }

    @Test
    void aTitleOrOwnerOfOnlyWhiteSpaceIsNoneAndTheRubricIsTitledByItsId() throws Exception {
        ObjectNode body = sample(DEVICE);
        body.put("semver", "9.4.3").put("description", " \r\n\t ").put("owner", "   ");
        JsonNode d = created(put(DEVICE, body, "e"));

        assertThat(d.has("description")).isFalse();
        assertThat(d.has("owner")).isFalse();
        assertThat(d.get("rubricDescription").asText()).isEqualTo(DEVICE);
    }

    @Test
    void titleIsNoLongerAcceptedOnASave() throws Exception {
        ObjectNode body = sample(DEVICE);
        body.put("semver", "9.7.0");
        body.set("title", body.remove("description"));

        JsonNode p = problem(put(DEVICE, body, "e"), 400);

        assertThat(p.get("errors").toString()).contains("unknown property 'title'");
        assertThat(versionRepository.findByRubricIdAndSemverAndDeletedFalse(DEVICE, "9.7.0")).isEmpty();
    }

    @Test
    void aDraftStoredUnderTheOldNameShowsDescriptionAndKeepsItsDryRunWhenSavedUnchanged() throws Exception {
        ObjectNode body = sample(DEVICE);
        body.put("semver", "9.7.1");
        created(put(DEVICE, body, "e"));
        // the row as a save before the rename wrote it: "title" in the definition, and that text's checksum
        RubricVersion saved = versionRepository.findByRubricIdAndSemverAndDeletedFalse(DEVICE, "9.7.1").orElseThrow();
        String oldDefinition = StoredDefinitions.beforeRename(saved.getDefinitionJson());
        String oldChecksum = HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256")
                .digest(oldDefinition.getBytes(StandardCharsets.UTF_8)));
        saved.setDefinitionJson(oldDefinition);
        saved.setChecksum(oldChecksum);
        versionRepository.saveAndFlush(saved);
        setDryRun(DEVICE, "9.7.1", "ACCEPTABLE");

        JsonNode read = getVersionOk(DEVICE, "9.7.1").get("definition");
        assertThat(read.get("description")).isEqualTo(body.get("description"));
        assertThat(read.has("title")).isFalse();

        JsonNode again = created(put(DEVICE, body, "e"));
        assertThat(again.get("checksum").asText()).isEqualToIgnoringCase(oldChecksum);
        assertThat(again.get("dryRunStatus").asText()).isEqualTo("ACCEPTABLE");

        body.put("description", "A changed description");
        JsonNode changed = created(put(DEVICE, body, "e"));
        assertThat(changed.get("checksum").asText()).isNotEqualToIgnoringCase(oldChecksum);
        assertThat(changed.has("dryRunStatus")).isFalse();
    }

    @Test
    void ownerOf128IsFineAnd129Is400() throws Exception {
        ObjectNode ok = sample(DEVICE);
        ok.put("semver", "9.5.0").put("owner", "o".repeat(128));
        created(put(DEVICE, ok, "e"));
        ObjectNode bad = sample(DEVICE);
        bad.put("semver", "9.5.1").put("owner", "o".repeat(129));
        assertThat(problem(put(DEVICE, bad, "e"), 400).get("errors").toString()).contains("owner");
    }

    @Test
    void emptyDimensionsIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.putArray("dimensions");
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void unknownDimensionIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.putArray("dimensions").add("ACCURACY");
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void emptyChecksIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.putArray("checks");
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void missingScoringPolicyIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.remove("scoringPolicy");
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void missingChecksIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.remove("checks");
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void duplicateCheckIdsAre400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        ((ObjectNode) bad.get("checks").get(1)).put("id", bad.get("checks").get(0).get("id").asText());
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void duplicateOrdinalsAre400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        ((ObjectNode) bad.get("checks").get(1)).put("ordinal", bad.get("checks").get(0).get("ordinal").asInt());
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void negativeOrdinalIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        ((ObjectNode) bad.get("checks").get(0)).put("ordinal", -1);
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void checkIdOf129CharactersIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        ((ObjectNode) bad.get("checks").get(0)).put("id", "c".repeat(129));
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void invalidFhirPathIs400() throws Exception {
        ObjectNode bad = synthetic("badpath", "1.0.0", "t", "o", "CONFORMANCE");
        ((ObjectNode) bad.get("checks").get(0).get("parameters")).put("expression", "Patient.name.(((");
        problem(put("badpath", bad, "e"), 400);
    }

    @Test
    void unknownCheckParameterIs400() throws Exception {
        ObjectNode bad = synthetic("badparam", "1.0.0", "t", "o", "CONFORMANCE");
        ((ObjectNode) bad.get("checks").get(0).get("parameters")).put("surprise", "x");
        problem(put("badparam", bad, "e"), 400);
    }

    @Test
    void aTypeOnTheWrongDimensionIs400() throws Exception {
        ObjectNode bad = synthetic("baddim", "1.0.0", "t", "o", "CONFORMANCE");
        ObjectNode check = (ObjectNode) bad.get("checks").get(0);
        check.put("type", "TERMINOLOGY").putObject("parameters");
        problem(put("baddim", bad, "e"), 400);
    }

    @Test
    void severityOutsideTheListIs400() throws Exception {
        ObjectNode bad = sample(DEVICE);
        ((ObjectNode) bad.get("checks").get(0)).put("severityOverride", "FATAL");
        problem(put(DEVICE, bad, "e"), 400);
    }

    @Test
    void unknownTopLevelKeyIs400AndNamesIt() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.put("colour", "red");
        assertThat(problem(put(DEVICE, bad, "e"), 400).get("errors").toString()).contains("colour");
    }

    @Test
    void unknownCheckKeyIs400AndSaysWhere() throws Exception {
        ObjectNode bad = sample(DEVICE);
        ((ObjectNode) bad.get("checks").get(2)).put("colour", "red");
        assertThat(problem(put(DEVICE, bad, "e"), 400).get("errors").toString()).contains("checks[2]");
    }

    @Test
    void everyBrokenRuleIsListed() throws Exception {
        ObjectNode bad = sample(DEVICE);
        bad.put("description", "t".repeat(700)).put("owner", "o".repeat(200)).put("semver", "x");
        assertThat(problem(put(DEVICE, bad, "e"), 400).get("errors").size()).isGreaterThanOrEqualTo(3);
    }

    @ParameterizedTest(name = "malformed JSON [{0}] is a 400")
    @ValueSource(strings = {"{", "not json", "[]", "\"text\"", "", "{\"id\":", "{\"id\":\"a\",\"id\":\"b\"}"})
    void malformedJsonIs400(String text) throws Exception {
        MvcResult r = put(DEVICE, text, MediaType.APPLICATION_JSON, "e", null, null);
        assertThat(r.getResponse().getStatus()).as(text).isEqualTo(400);
    }

    @ParameterizedTest(name = "malformed YAML [{0}] is a 400")
    @ValueSource(strings = {"id: [unclosed", "\t- bad: indent: here", "just text", "- a\n- b"})
    void malformedYamlIs400(String text) throws Exception {
        MvcResult r = put(DEVICE, text, YAML, "e", null, null);
        assertThat(r.getResponse().getStatus()).as(text).isEqualTo(400);
    }

    @Test
    void duplicateYamlKeyIs400() throws Exception {
        String yaml = SAMPLE_TEXT.get("ach-monthly-device-comprehensive.yaml") + "\nsemver: 9.9.9\n";
        problem(put(DEVICE, yaml, YAML, "e", null, null), 400);
    }

    @Test
    void aBodyOverTheLimitIs400() throws Exception {
        ObjectNode big = sample(DEVICE);
        big.put("semver", "9.6.0").put("description", "x".repeat(300_000));
        MvcResult r = put(DEVICE, big, "e");
        assertThat(r.getResponse().getStatus()).isEqualTo(400);
        assertThat(problem(r, 400).get("detail").asText()).contains("exceeds maximum size");
    }

    @Test
    void aBodyJustUnderTheLimitIsNotRefusedForItsSize() throws Exception {
        ObjectNode big = sample(DEVICE);
        big.put("semver", "9.6.1").put("description", "x".repeat(200));
        big.put("owner", "o");
        // a body well under 262144 bytes (the samples are 12-25 KB) is not refused for size
        assertThat(big.toString().getBytes(StandardCharsets.UTF_8).length).isLessThan(262_144);
        created(put(DEVICE, big, "e"));
    }

    @Test
    void aRefusedBodyLeavesNothingBehind() throws Exception {
        long versions = versionRepository.count();
        long checks = checkRepository.count();
        long events = eventRepository.count();
        ObjectNode bad = sample(DEVICE);
        bad.put("semver", "9.7.0").put("colour", "red");
        problem(put(DEVICE, bad, "e"), 400);
        ObjectNode bad2 = sample(DEVICE);
        bad2.put("semver", "9.7.0");
        ((ObjectNode) bad2.get("checks").get(0)).put("ordinal", -5);
        problem(put(DEVICE, bad2, "e"), 400);
        assertThat(versionRepository.count()).isEqualTo(versions);
        assertThat(checkRepository.count()).isEqualTo(checks);
        assertThat(eventRepository.count()).isEqualTo(events);
        assertThat(getVersionRaw(DEVICE, "9.7.0").getResponse().getStatus()).isEqualTo(404);
    }

    // ================================================================================================================
    // lifecycle log
    // ================================================================================================================

    @Test
    void everySaveIsRecordedInTheRubricsHistory() throws Exception {
        long before = eventRepository.count();
        ObjectNode next = sample(DEVICE);
        next.put("semver", "9.8.0");
        created(put(DEVICE, next, "creator"));
        created(put(DEVICE, sample(DEVICE), "editor"));
        assertThat(eventRepository.count()).isEqualTo(before + 2);
    }
}
