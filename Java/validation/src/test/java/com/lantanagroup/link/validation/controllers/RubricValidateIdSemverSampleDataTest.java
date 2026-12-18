package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.records.RubricVersionKey;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.context.annotation.Import;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MvcResult;

import java.nio.charset.StandardCharsets;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;

/**
 * {@code GET /rubrics/{rubricId}/versions/{semver}/$validate-id-semver} (N2), against the sample rubrics on a real
 * database: what is taken and in which status, the suggested version, normalisation, that nothing is created, and
 * that {@code valid} agrees with what a save of the same id and semver is answered.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricValidateIdSemverSampleDataTest extends RubricSampleDataTestBase {

    private static final String ROUTE = BASE + "/{rubricId}/versions/{semver}/$validate-id-semver";

    private JsonNode check(String rubricId, String semver) throws Exception {
        // the template encodes each value, as a client is told to
        MvcResult r = mvc.perform(get(ROUTE, rubricId, semver)).andReturn();
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        JsonNode envelope = JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
        assertThat(envelope.get("status").asInt()).isEqualTo(200);
        assertThat(envelope.get("message").asText()).isEqualTo("Rubric id and version checked");
        assertThat(envelope.has("timestamp")).isTrue();
        return envelope.get("data");
    }

    // ------------------------------------------------------------------------------------ what is taken

    @ParameterizedTest(name = "{0} {1}: exists as {2}")
    @CsvSource({
            CONDITION + ", 1.0.0, PUBLISHED",
            CONDITION + ", 1.1.0, RETIRED",
            VITALS + ", 2.0.0, PUBLISHED",
            VITALS + ", 1.0.0, RETIRED",
            VITALS + ", 2.1.0, DRAFT",
            SEMVER_ORDER + ", 1.10.0, DRAFT"
    })
    void anExistingVersionGivesItsStatus(String rubricId, String semver, String status) throws Exception {
        JsonNode data = check(rubricId, semver);

        assertThat(data.at("/id/value").asText()).isEqualTo(rubricId);
        assertThat(data.at("/id/valid").asBoolean()).isTrue();
        assertThat(data.at("/id/exists").asBoolean()).isTrue();
        assertThat(data.at("/semver/value").asText()).isEqualTo(semver);
        assertThat(data.at("/semver/valid").asBoolean()).isTrue();
        assertThat(data.at("/semver/exists").asBoolean()).isTrue();
        assertThat(data.at("/semver/existingStatus").asText()).isEqualTo(status);
    }

    @Test
    @DisplayName("a free version of an existing rubric: the id exists, the version does not, and there is no existingStatus")
    void aFreeVersionOfAnExistingRubric() throws Exception {
        JsonNode data = check(VITALS, "3.0.0");

        assertThat(data.at("/id/exists").asBoolean()).isTrue();
        assertThat(data.at("/semver/valid").asBoolean()).isTrue();
        assertThat(data.at("/semver/exists").asBoolean()).isFalse();
        assertThat(data.get("semver").has("existingStatus")).isFalse();
    }

    @Test
    @DisplayName("a rubric that does not exist: valid, nothing exists, and 1.0.0 is suggested")
    void aNewRubric() throws Exception {
        JsonNode data = check("brand-new-rubric", "1.0.0");

        assertThat(data.at("/id/valid").asBoolean()).isTrue();
        assertThat(data.at("/id/exists").asBoolean()).isFalse();
        assertThat(data.at("/semver/valid").asBoolean()).isTrue();
        assertThat(data.at("/semver/exists").asBoolean()).isFalse();
        assertThat(data.get("semver").has("existingStatus")).isFalse();
        assertThat(data.get("suggestedSemver").asText()).isEqualTo("1.0.0");
    }

    @Test
    @DisplayName("a version is taken only under its own rubric: 2.1.0 of vitals is not 2.1.0 of another rubric")
    void aVersionBelongsToItsRubric() throws Exception {
        assertThat(check(VITALS, "2.1.0").at("/semver/exists").asBoolean()).isTrue();
        assertThat(check(ENCOUNTER, "2.1.0").at("/semver/exists").asBoolean()).isFalse();
    }

    // ------------------------------------------------------------------------------------ the suggestion

    @ParameterizedTest(name = "{0}: {1}")
    @CsvSource({
            // 1.0.0 PUBLISHED and 1.1.0 RETIRED: a retired version still holds its number
            CONDITION + ", 1.1.1",
            // 2.0.0, 1.0.0 and 2.1.0, whatever their status
            VITALS + ", 2.1.1",
            // 1.9.0, 2.0.0, 1.2.0 and 1.10.0: the highest by number, not by text
            SEMVER_ORDER + ", 2.0.1",
            ENCOUNTER + ", 1.1.1",
            "no-such-rubric, 1.0.0"
    })
    void suggestsTheNextPatchOfTheHighestVersion(String rubricId, String suggested) throws Exception {
        assertThat(check(rubricId, "9.9.9").get("suggestedSemver").asText()).isEqualTo(suggested);
    }

    @Test
    @DisplayName("the suggestion does not depend on the version typed, valid or not")
    void suggestionIgnoresTheTypedVersion() throws Exception {
        for (String typed : new String[]{"1.0.0", "2.1.0", "not-a-version", "0.0.0"}) {
            assertThat(check(VITALS, typed).get("suggestedSemver").asText()).as(typed).isEqualTo("2.1.1");
        }
    }

    @Test
    @DisplayName("the suggested version is free: a save of it is accepted, and it is then reported as taken")
    void theSuggestionCanBeSaved() throws Exception {
        String suggested = check(SEMVER_ORDER, "1.0.0").get("suggestedSemver").asText();
        assertThat(check(SEMVER_ORDER, suggested).at("/semver/exists").asBoolean()).isFalse();

        save(SEMVER_ORDER, json(synthetic(SEMVER_ORDER, suggested, "Semver Order", "order-owner", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");

        JsonNode after = check(SEMVER_ORDER, suggested);
        assertThat(after.at("/semver/exists").asBoolean()).isTrue();
        assertThat(after.at("/semver/existingStatus").asText()).isEqualTo("DRAFT");
        assertThat(after.get("suggestedSemver").asText()).isEqualTo("2.0.2");
    }

    // ------------------------------------------------------------------------------------ normalisation

    @ParameterizedTest(name = "{0} is looked up as 2.1.0")
    @ValueSource(strings = {"02.1.0", "2.01.0", "2.1.00", "002.001.000"})
    void leadingZerosAreLookedUpNormalised(String typed) throws Exception {
        JsonNode data = check(VITALS, typed);

        assertThat(data.at("/semver/value").asText()).as("echoed as typed").isEqualTo(typed);
        assertThat(data.at("/semver/valid").asBoolean()).isTrue();
        assertThat(data.at("/semver/exists").asBoolean()).isTrue();
        assertThat(data.at("/semver/existingStatus").asText()).isEqualTo("DRAFT");
    }

    // ------------------------------------------------------------------------------------ bad forms

    @ParameterizedTest(name = "[{index}] id \"{0}\" is not valid")
    @ValueSource(strings = {"ab", "Vitals", "UPPER-case", "under_score", "trailing-", "-leading", "double..dot",
            "a--b", "has space", " " + VITALS, VITALS + " ", "café-rubric", "dot.", ".dot"})
    void anInvalidIdIsAnsweredNotRefused(String id) throws Exception {
        JsonNode data = check(id, "1.0.0");

        assertThat(data.at("/id/value").asText()).isEqualTo(id);
        assertThat(data.at("/id/valid").asBoolean()).isFalse();
        assertThat(data.at("/id/exists").asBoolean()).isFalse();
        assertThat(data.at("/semver/exists").asBoolean()).isFalse();
        assertThat(data.get("suggestedSemver").asText()).isEqualTo("1.0.0");
    }

    @Test
    @DisplayName("an id is 3 to 128 characters")
    void idLength() throws Exception {
        assertThat(check("abc", "1.0.0").at("/id/valid").asBoolean()).isTrue();
        assertThat(check("a".repeat(128), "1.0.0").at("/id/valid").asBoolean()).isTrue();
        assertThat(check("a".repeat(129), "1.0.0").at("/id/valid").asBoolean()).isFalse();
    }

    @ParameterizedTest(name = "[{index}] semver \"{0}\" is not valid")
    @ValueSource(strings = {"1", "1.2", "1.2.3.4", "1.2.3-beta", "1.2.3+build", "v1.2.3", "1.2.x", "a.b.c",
            "0.0.0", "00.0.000", " 1.2.3", "1.2.3 ", "1. 2.3", "-1.2.3", "1.2.-3", "1..3",
            "99999999999999999999.0.0", "1.0.99999999999999999999", "١.٢.٣"})
    void anInvalidSemverIsAnsweredNotRefused(String semver) throws Exception {
        JsonNode data = check(VITALS, semver);

        assertThat(data.at("/semver/value").asText()).isEqualTo(semver);
        assertThat(data.at("/semver/valid").asBoolean()).isFalse();
        assertThat(data.at("/semver/exists").asBoolean()).isFalse();
        assertThat(data.get("semver").has("existingStatus")).isFalse();
        assertThat(data.at("/id/exists").asBoolean()).as("the id is still checked").isTrue();
    }

    @Test
    @DisplayName("a semver is at most 32 characters")
    void semverLength() throws Exception {
        String thirtyTwo = "1." + "0".repeat(28) + ".1";
        assertThat(thirtyTwo).hasSize(32);
        assertThat(check(VITALS, thirtyTwo).at("/semver/valid").asBoolean()).isTrue();
        assertThat(check(VITALS, "1." + "0".repeat(29) + ".1").at("/semver/valid").asBoolean()).isFalse();
    }

    // ------------------------------------------------------------------------------------ agreement with a save

    // N2 is there so a save is not tried and refused: what it calls valid and free a save accepts, and what it calls
    // invalid a save refuses with a 400
    @ParameterizedTest(name = "[{index}] {0} {1}: the save agrees")
    @CsvSource(delimiter = '|', value = {
            "n2-agree       | 1.0.0",
            "n2-agree       | 01.02.03",
            "n2-agree       | 1." + "0000000000000000000000000000" + ".1",
            "n2-agree       | 0.0.0",
            "n2-agree       | 00.000.0",
            "n2-agree       | 1.2",
            "n2-agree       | 1.2.3-rc.1",
            "n2-agree       | 99999999999999999999.0.0",
            "ab             | 1.0.0",
            "N2-Agree       | 1.0.0",
            "n2_agree       | 1.0.0",
            "n2.agree.v1    | 1.0.0",
            // spaces around the value: quoted, since an unquoted CSV value is trimmed
            "n2-agree       | ' 1.2.3'",
            "n2-agree       | '1.2.3 '",
            "n2-agree       | ' 1.2.3 '",
            "n2-agree       | '1.2.3\t'",
            "' n2-agree'    | 1.0.0",
            "'n2-agree '    | 1.0.0",
            "' n2-agree '   | 1.0.0"
    })
    void validAgreesWithASave(String id, String semver) throws Exception {
        JsonNode data = check(id, semver);
        boolean valid = data.at("/id/valid").asBoolean() && data.at("/semver/valid").asBoolean();
        assertThat(data.at("/semver/exists").asBoolean()).isFalse();

        MvcResult saved = mvc.perform(post(BASE + "/{rubricId}/versions", id)
                .contentType(MediaType.APPLICATION_JSON)
                .content(json(synthetic(id, semver, "Agree", "agree-owner", "CONFORMANCE")))
                .principal(() -> "loader")).andReturn();

        assertThat(saved.getResponse().getStatus()).as(saved.getResponse().getContentAsString())
                .isEqualTo(valid ? 201 : 400);
    }

    @Test
    @DisplayName("a version N2 reports as taken is one a save would not create again")
    void takenAgreesWithASave() throws Exception {
        assertThat(check(VITALS, "2.0.0").at("/semver/existingStatus").asText()).isEqualTo("PUBLISHED");

        MvcResult saved = mvc.perform(post(BASE + "/{rubricId}/versions", VITALS)
                .contentType(MediaType.APPLICATION_JSON)
                .content(json(variant(SAMPLE_TREE.get(VITALS), "2.0.0", "Changed", "team-x", null)))
                .principal(() -> "loader")).andReturn();

        assertThat(saved.getResponse().getStatus()).as(saved.getResponse().getContentAsString()).isEqualTo(409);
    }

    // ------------------------------------------------------------------------------------ the query

    @Test
    @DisplayName("the lighter query reads every version of the rubric, whatever its status, with that status, and no other rubric's")
    void keysQueryReturnsEveryVersion() {
        assertThat(versionRepository.findKeysByRubricId(VITALS)).containsExactlyInAnyOrder(
                new RubricVersionKey("2.0.0", RubricVersionStatus.PUBLISHED),
                new RubricVersionKey("1.0.0", RubricVersionStatus.RETIRED),
                new RubricVersionKey("2.1.0", RubricVersionStatus.DRAFT));
        assertThat(versionRepository.findKeysByRubricId("no-such-rubric")).isEmpty();
    }

    // ------------------------------------------------------------------------------------ read only

    @Test
    @DisplayName("nothing is created or changed, whatever is checked")
    void nothingIsCreated() throws Exception {
        long rubrics = rubricRepository.count();
        long versions = versionRepository.count();
        long events = eventRepository.count();

        check("never-created", "1.0.0");
        check(VITALS, "9.0.0");
        check(VITALS, "2.1.0");
        check("Bad Id", "bad");

        assertThat(rubricRepository.count()).isEqualTo(rubrics);
        assertThat(versionRepository.count()).isEqualTo(versions);
        assertThat(eventRepository.count()).isEqualTo(events);
        assertThat(rubricRepository.existsById("never-created")).isFalse();
    }

    @Test
    @DisplayName("only GET: a POST to the same route is not this endpoint")
    void onlyGet() throws Exception {
        MvcResult r = mvc.perform(post(ROUTE, VITALS, "1.0.0")).andReturn();

        assertThat(r.getResponse().getStatus()).isEqualTo(405);
        assertThat(rubricRepository.count()).isEqualTo(TOTAL_RUBRICS);
    }
}
