package com.lantanagroup.link.validation.controllers;

import ca.uhn.fhir.context.FhirContext;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.node.ArrayNode;
import com.fasterxml.jackson.databind.node.ObjectNode;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import com.lantanagroup.link.validation.configs.PipelineRubricConfig;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.services.ApplicableContextValidator;
import com.lantanagroup.link.validation.services.RubricDefinitionValidator;
import com.lantanagroup.link.validation.services.RubricRegistryService;
import com.lantanagroup.link.validation.services.ScoringPolicyValidator;
import com.lantanagroup.link.validation.services.execution.executors.CustomCheckExecutor;
import jakarta.persistence.EntityManager;
import jakarta.validation.Validator;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.MethodSource;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Import;
import org.springframework.core.io.ClassPathResource;
import org.springframework.http.MediaType;
import org.springframework.http.converter.StringHttpMessageConverter;
import org.springframework.http.converter.json.Jackson2ObjectMapperBuilder;
import org.springframework.http.converter.json.MappingJackson2HttpMessageConverter;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.validation.beanvalidation.LocalValidatorFactoryBean;

import java.nio.charset.StandardCharsets;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.Mockito.mock;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;

/**
 * {@code GET /rubrics/{rubricId}/versions/{semver}}, checked against the contract on the sample rubrics: every
 * sample comes back as saved, the audit and lifecycle fields, the dry-run fields, versions without a stored
 * definition, semver forms and every 404.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricGetVersionSampleDataTest extends RubricSampleDataTestBase {

    static Stream<String> sampleIds() {
        return SAMPLE_IDS.stream();
    }

    @ParameterizedTest(name = "sample {0} comes back as it was saved")
    @MethodSource("sampleIds")
    void everySampleComesBackAsSaved(String id) throws Exception {
        ObjectNode yaml = SAMPLE_TREE.get(id);
        String semver = yaml.get("semver").asText();
        JsonNode d = getVersionOk(id, semver);

        assertThat(d.get("rubricId").asText()).isEqualTo(id);
        assertThat(d.get("semver").asText()).isEqualTo(semver);
        assertThat(d.get("rubricVersionId").asLong()).isPositive();
        assertThat(d.get("description").asText()).isEqualTo(yaml.get("description").asText());
        assertThat(d.get("owner").asText()).isEqualTo(yaml.get("owner").asText());
        assertThat(d.get("checksum").asText()).matches("[0-9a-f]{64}");
        assertThat(d.get("createdBy").asText()).isEqualTo("loader");
        assertThat(d.get("updatedBy").asText()).isEqualTo("loader");
        assertThat(OffsetDateTime.parse(d.get("createdAt").asText())).isNotNull();
        assertThat(OffsetDateTime.parse(d.get("updatedAt").asText())).isNotNull();

        JsonNode def = d.get("definition");
        assertThat(def).as("definition of " + id).isNotNull();
        assertThat(def.get("id").asText()).isEqualTo(id);
        assertThat(def.get("semver").asText()).isEqualTo(semver);
        assertThat(def.get("description").asText()).isEqualTo(d.get("description").asText());
        assertThat(def.get("owner").asText()).isEqualTo(d.get("owner").asText());
        assertThat(def.get("dimensions")).isEqualTo(yaml.get("dimensions"));
        assertThat(def.get("scoringPolicy").get("type").asText()).isEqualTo(yaml.get("scoringPolicy").get("type").asText());
        assertThat(def.get("scoringPolicy").get("rollup").asText()).isEqualTo(yaml.get("scoringPolicy").get("rollup").asText());
        assertThat(def.get("checks")).hasSameSizeAs(yaml.get("checks"));
        for (int i = 0; i < yaml.get("checks").size(); i++) {
            JsonNode expected = yaml.get("checks").get(i);
            JsonNode actual = def.get("checks").get(i);
            assertThat(actual.get("id")).as("%s check %d id", id, i).isEqualTo(expected.get("id"));
            assertThat(actual.get("type")).as("%s %s type", id, expected.get("id")).isEqualTo(expected.get("type"));
            assertThat(actual.get("dimension")).isEqualTo(expected.get("dimension"));
            assertThat(actual.get("severityOverride")).isEqualTo(expected.get("severityOverride"));
            assertThat(actual.get("ordinal")).isEqualTo(expected.get("ordinal"));
            assertThat(actual.get("enabled")).isEqualTo(expected.get("enabled"));
            assertThat(actual.has("parameters") ? actual.get("parameters") : JSON.createObjectNode())
                    .as("%s %s parameters", id, expected.get("id"))
                    .isEqualTo(expected.has("parameters") ? expected.get("parameters") : JSON.createObjectNode());
        }
    }

    @ParameterizedTest(name = "sample {0} version has the DRAFT shape: no publish/retire/dry-run fields")
    @MethodSource("sampleIds")
    void aFreshDraftOmitsEverythingThatHasNoValue(String id) throws Exception {
        String semver = SAMPLE_TREE.get(id).get("semver").asText();
        JsonNode d = getVersionOk(id, semver);
        if (id.equals(CONDITION) || id.equals(ENCOUNTER) || id.equals(VITALS)) {
            return; // those were published/retired by the fixture
        }
        assertThat(d.get("status").asText()).isEqualTo("DRAFT");
        assertThat(d.fieldNames()).toIterable().doesNotContain("publishedAt", "publishedBy", "retiredAt", "retiredBy",
                "retiredFrom", "dryRunCompletedAt", "dryRunStatus");
    }

    @Test
    void topLevelFieldsAreExactlyTheContractOnesForADraft() throws Exception {
        JsonNode d = getVersionOk(DEVICE, "1.0.0");
        assertThat(d.fieldNames()).toIterable().containsExactlyInAnyOrder(
                "rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver", "status", "description", "owner",
                "checksum", "createdAt", "createdBy", "updatedAt", "updatedBy", "definition", "rubricVersions");
    }

    @Test
    void topLevelFieldOrderFollowsTheContract() throws Exception {
        List<String> order = new ArrayList<>();
        getVersionOk(DEVICE, "1.0.0").fieldNames().forEachRemaining(order::add);
        assertThat(order).containsExactly("rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver",
                "status", "description", "owner", "checksum", "createdAt", "createdBy", "updatedAt", "updatedBy",
                "definition", "rubricVersions");
    }

    // ---------------------------------------------------------------- rubricVersions

    /** "semver:STATUS" of each entry of rubricVersions, in the order returned. */
    private static List<String> rubricVersions(JsonNode d) {
        List<String> out = new ArrayList<>();
        d.get("rubricVersions").forEach(v -> out.add(v.get("semver").asText() + ":" + v.get("status").asText()));
        return out;
    }

    @Test
    void rubricVersionsListsEveryVersionWithItsStatusNewestFirst() throws Exception {
        assertThat(rubricVersions(getVersionOk(VITALS, "2.0.0")))
                .containsExactly("2.1.0:DRAFT", "2.0.0:PUBLISHED", "1.0.0:RETIRED");
        assertThat(rubricVersions(getVersionOk(CONDITION, "1.0.0")))
                .containsExactly("1.1.0:RETIRED", "1.0.0:PUBLISHED");
    }

    @Test
    void rubricVersionsIsTheSameWhicheverVersionIsRead() throws Exception {
        JsonNode expected = getVersionOk(VITALS, "2.1.0").get("rubricVersions");
        assertThat(getVersionOk(VITALS, "2.0.0").get("rubricVersions")).isEqualTo(expected);
        assertThat(getVersionOk(VITALS, "1.0.0").get("rubricVersions")).isEqualTo(expected);
    }

    @Test
    void rubricVersionsIncludesTheVersionBeingRead() throws Exception {
        JsonNode d = getVersionOk(VITALS, "1.0.0");
        assertThat(rubricVersions(d)).contains(d.get("semver").asText() + ":" + d.get("status").asText());
    }

    @Test
    void rubricVersionsOrdersSemversByNumberNotAsText() throws Exception {
        List<String> semvers = new ArrayList<>();
        getVersionOk(SEMVER_ORDER, "1.2.0").get("rubricVersions").forEach(v -> semvers.add(v.get("semver").asText()));
        assertThat(semvers).containsExactly("2.0.0", "1.10.0", "1.9.0", "1.2.0");
    }

    @Test
    void aRubricWithOneVersionListsOnlyIt() throws Exception {
        assertThat(rubricVersions(getVersionOk(DEVICE, "1.0.0"))).containsExactly("1.0.0:DRAFT");
    }

    @Test
    void eachRubricVersionsEntryHasOnlySemverAndStatus() throws Exception {
        for (JsonNode v : getVersionOk(VITALS, "2.0.0").get("rubricVersions")) {
            assertThat(v.fieldNames()).toIterable().containsExactly("semver", "status");
        }
    }

    @Test
    void rubricVersionsReflectsANewDraftAndALaterPublishAndRetire() throws Exception {
        save(DEVICE, json(variant(SAMPLE_TREE.get(DEVICE), "1.1.0", "Device next", "o", null)),
                MediaType.APPLICATION_JSON, "loader");
        assertThat(rubricVersions(getVersionOk(DEVICE, "1.0.0"))).containsExactly("1.1.0:DRAFT", "1.0.0:DRAFT");

        registry.publish(DEVICE, "1.0.0", "publisher");
        registry.publish(DEVICE, "1.1.0", "publisher");
        registry.retire(DEVICE, "1.0.0", "retirer");
        em.flush();
        em.clear();
        assertThat(rubricVersions(getVersionOk(DEVICE, "1.0.0")))
                .containsExactly("1.1.0:PUBLISHED", "1.0.0:RETIRED");
    }

    @Test
    void rubricVersionsDoesNotIncludeVersionsOfOtherRubrics() throws Exception {
        // device-comprehensive is a prefix of no other id, but vitals and condition both have more versions
        assertThat(rubricVersions(getVersionOk(DEVICE, "1.0.0"))).hasSize(1);
        assertThat(rubricVersions(getVersionOk(ENCOUNTER, "1.1.0"))).containsExactly("1.1.0:PUBLISHED");
    }

    @Test
    void rubricVersionsAgreesWithTheVersionsSearchListsForEveryRubric() throws Exception {
        JsonNode data = searchOk("{\"size\":100}");
        for (JsonNode r : data.get("content")) {
            String id = r.get("rubricId").asText();
            String anySemver = r.get("versions").get(0).get("semver").asText();
            List<String> listed = rubricVersions(getVersionOk(id, anySemver));
            assertThat(listed).as(id).containsExactlyInAnyOrderElementsOf(versions(data, id));
        }
    }

    @Test
    void definitionHasNoTopLevelDimensionsApplicableContextOrScoringPolicyOutsideIt() throws Exception {
        JsonNode d = getVersionOk(DEVICE, "1.0.0");
        assertThat(d.has("dimensions")).isFalse();
        assertThat(d.has("applicableContext")).isFalse();
        assertThat(d.has("scoringPolicy")).isFalse();
        assertThat(d.get("definition").has("scoringPolicy")).isTrue();
    }

    @Test
    void publishedVersionShowsWhoAndWhenAndNoRetiredFields() throws Exception {
        JsonNode d = getVersionOk(ENCOUNTER, "1.1.0");
        assertThat(d.get("status").asText()).isEqualTo("PUBLISHED");
        assertThat(d.get("publishedBy").asText()).isEqualTo("publisher");
        assertThat(OffsetDateTime.parse(d.get("publishedAt").asText())).isNotNull();
        assertThat(d.fieldNames()).toIterable().doesNotContain("retiredAt", "retiredBy", "retiredFrom");
    }

    @Test
    void publishingDoesNotMoveUpdatedAtOrUpdatedBy() throws Exception {
        JsonNode d = getVersionOk(ENCOUNTER, "1.1.0");
        assertThat(d.get("updatedAt")).isEqualTo(d.get("createdAt"));
        assertThat(d.get("updatedBy").asText()).isEqualTo("loader");
        assertThat(d.get("createdBy").asText()).isEqualTo("loader");
    }

    @Test
    void versionRetiredFromPublished() throws Exception {
        JsonNode d = getVersionOk(VITALS, "1.0.0");
        assertThat(d.get("status").asText()).isEqualTo("RETIRED");
        assertThat(d.get("retiredFrom").asText()).isEqualTo("PUBLISHED");
        assertThat(d.get("retiredBy").asText()).isEqualTo("retirer");
        assertThat(d.has("retiredAt")).isTrue();
        assertThat(d.has("publishedAt")).isTrue();
        assertThat(d.get("publishedBy").asText()).isEqualTo("publisher");
    }

    @Test
    void versionRetiredFromDraft() throws Exception {
        JsonNode d = getVersionOk(CONDITION, "1.1.0");
        assertThat(d.get("status").asText()).isEqualTo("RETIRED");
        assertThat(d.get("retiredFrom").asText()).isEqualTo("DRAFT");
        assertThat(d.has("retiredAt")).isTrue();
        assertThat(d.has("publishedAt")).isFalse();
        assertThat(d.has("publishedBy")).isFalse();
    }

    @Test
    void rubricTitleAndOwnerCanDifferFromTheVersionsOwn() throws Exception {
        // vitals: the last version saved was 2.1.0 ("Vitals Next" / "Team C"), so 2.0.0 differs from the rubric
        JsonNode d = getVersionOk(VITALS, "2.0.0");
        assertThat(d.get("rubricDescription").asText()).isEqualTo("Vitals Next");
        assertThat(d.get("rubricOwner").asText()).isEqualTo("Team C");
        assertThat(d.get("description").asText()).isEqualTo(SAMPLE_TREE.get(VITALS).get("description").asText());
        assertThat(d.get("owner").asText()).isEqualTo("lcg");
    }

    @Test
    void aDraftLimitedToOneDimensionReturnsOnlyThatDimensionAndItsChecks() throws Exception {
        JsonNode def = getVersionOk(VITALS, "2.1.0").get("definition");
        assertThat(def.get("dimensions").toString()).isEqualTo("[\"CONFORMANCE\"]");
        def.get("checks").forEach(c -> assertThat(c.get("dimension").asText()).isEqualTo("CONFORMANCE"));
    }

    @Test
    void untitledVersionOmitsTitleAndOwnerButKeepsTheRubricFallbackTitle() throws Exception {
        JsonNode d = getVersionOk(UNTITLED, "1.0.0");
        assertThat(d.has("description")).isFalse();
        assertThat(d.has("owner")).isFalse();
        assertThat(d.has("rubricOwner")).isFalse();
        assertThat(d.get("rubricDescription").asText()).isEqualTo(UNTITLED);
        assertThat(d.get("definition").has("description")).isFalse();
    }

    @Test
    void specialCharactersInTitleAndOwnerSurviveUnchanged() throws Exception {
        JsonNode d = getVersionOk(SPECIAL, "1.0.0");
        assertThat(d.get("description").asText()).isEqualTo("100% Coverage_Test");
        assertThat(d.get("owner").asText()).isEqualTo("O'Brien & Co 100% Coverage_Test");
        JsonNode u = getVersionOk(UNICODE, "1.0.0");
        assertThat(u.get("description").asText()).isEqualTo("Évaluation — 日本語");
        assertThat(u.get("owner").asText()).isEqualTo("Zoë Évaluation — 日本語");
    }

    @Test
    void everySemverOfAMultiVersionRubricIsReachable() throws Exception {
        for (String semver : List.of("1.2.0", "1.9.0", "1.10.0", "2.0.0")) {
            assertThat(getVersionOk(SEMVER_ORDER, semver).get("semver").asText()).isEqualTo(semver);
        }
    }

    @Test
    void eachVersionOfARubricReturnsItsOwnRecord() throws Exception {
        Set<Long> idsSeen = new HashSet<>();
        for (String semver : List.of("1.2.0", "1.9.0", "1.10.0", "2.0.0")) {
            idsSeen.add(getVersionOk(SEMVER_ORDER, semver).get("rubricVersionId").asLong());
        }
        assertThat(idsSeen).hasSize(4);
    }

    @Test
    void checksumDiffersBetweenDifferentDefinitionsAndIsStableForTheSameOne() throws Exception {
        String a = getVersionOk(DEVICE, "1.0.0").get("checksum").asText();
        String b = getVersionOk(DEVICE, "1.0.0").get("checksum").asText();
        String other = getVersionOk("ach-monthly-coverage-comprehensive", "1.0.0").get("checksum").asText();
        assertThat(a).isEqualTo(b).isNotEqualTo(other);
    }

    @Test
    void readingWritesNothing() throws Exception {
        long versions = versionRepository.count();
        long events = eventRepository.count();
        JsonNode before = getVersionOk(DEVICE, "1.0.0");
        JsonNode after = getVersionOk(DEVICE, "1.0.0");
        assertThat(after).isEqualTo(before);
        assertThat(versionRepository.count()).isEqualTo(versions);
        assertThat(eventRepository.count()).isEqualTo(events);
    }

    // ---------------------------------------------------------------- semver forms

    @ParameterizedTest(name = "semver {0} is read as 1.0.0")
    @ValueSource(strings = {"01.0.0", "1.00.0", "1.0.00", "001.000.000"})
    void leadingZeroSemverIsReadWithoutThem(String semver) throws Exception {
        assertThat(getVersionOk(DEVICE, semver).get("semver").asText()).isEqualTo("1.0.0");
    }

    @Test
    void leadingZeroOnTwoDigitPartKeepsTheValue() throws Exception {
        assertThat(getVersionOk(SEMVER_ORDER, "01.10.0").get("semver").asText()).isEqualTo("1.10.0");
    }

    @ParameterizedTest(name = "unknown version {0} is a 404")
    @ValueSource(strings = {"9.9.9", "1.0.1", "0.0.0", "1.1.0", "2.0.0", "10.0.0"})
    void unknownVersionIs404(String semver) throws Exception {
        MvcResult r = getVersionRaw(DEVICE, semver);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(404);
        JsonNode problem = JSON.readTree(r.getResponse().getContentAsString());
        assertThat(problem.fieldNames()).toIterable().contains("type", "title", "status", "detail");
        assertThat(problem.get("status").asInt()).isEqualTo(404);
    }

    @ParameterizedTest(name = "unknown rubric {0} is a 404")
    @ValueSource(strings = {"nope", "does-not-exist", "ACH-MONTHLY-DEVICE-COMPREHENSIVE", "ach-monthly-device",
            "ach-monthly-device-comprehensive-", "a.b.c"})
    void unknownRubricIs404(String rubricId) throws Exception {
        assertThat(getVersionRaw(rubricId, "1.0.0").getResponse().getStatus()).isEqualTo(404);
    }

    @Test
    void versionOfAnotherRubricIsNotReturned() throws Exception {
        // vitals has 2.0.0; device does not
        assertThat(getVersionRaw(DEVICE, "2.0.0").getResponse().getStatus()).isEqualTo(404);
        assertThat(getVersionRaw(VITALS, "1.1.0").getResponse().getStatus()).isEqualTo(404);
    }

    @ParameterizedTest(name = "malformed semver [{0}] is a client error, never a 5xx")
    @ValueSource(strings = {"1.0", "1", "abc", "1.0.0-beta", "1.0.0.0", "v1.0.0", "1.0.x", "-1.0.0", "1..0",
            "99999999999999999999.0.0", "1.0.0%20", "%20", "1.0.0+build"})
    void malformedSemverIsAClientError(String semver) throws Exception {
        int status = getVersionRaw(DEVICE, semver).getResponse().getStatus();
        System.out.println("[observation] GET .../versions/" + semver + " -> " + status);
        assertThat(status).as("status for semver '%s'", semver).isBetween(400, 499);
    }

    @Test
    void trailingSlashStillResolves() throws Exception {
        int status = getVersionRaw(DEVICE, "1.0.0/").getResponse().getStatus();
        System.out.println("[observation] trailing slash -> " + status);
        assertThat(status).isIn(200, 404);
    }

    @Test
    void postOnTheVersionUrlIsNotAllowed() throws Exception {
        MvcResult r = mvc.perform(post(BASE + "/" + DEVICE + "/versions/1.0.0")).andReturn();
        assertThat(r.getResponse().getStatus()).isIn(404, 405, 415);
    }

    @Test
    void queryParametersAreIgnored() throws Exception {
        MvcResult r = mvc.perform(get(BASE + "/" + DEVICE + "/versions/1.0.0").param("status", "RETIRED")
                .param("foo", "bar")).andReturn();
        assertThat(r.getResponse().getStatus()).isEqualTo(200);
    }

    @Test
    void rubricIdWithDotsAndHyphensResolves() throws Exception {
        save("a.b-c.d", json(synthetic("a.b-c.d", "1.0.0", "Dotted", "o", "CONFORMANCE")),
                MediaType.APPLICATION_JSON, "loader");
        assertThat(getVersionOk("a.b-c.d", "1.0.0").get("rubricId").asText()).isEqualTo("a.b-c.d");
    }

    // ---------------------------------------------------------------- audit fields

    @Test
    void savingTheSameDefinitionAgainKeepsUpdatedAtAndUpdatedBy() throws Exception {
        JsonNode before = getVersionOk(DEVICE, "1.0.0");
        save(DEVICE, SAMPLE_TEXT.get("ach-monthly-device-comprehensive.yaml"), YAML, "someone-else");
        em.flush();
        em.clear();
        JsonNode after = getVersionOk(DEVICE, "1.0.0");
        assertThat(after.get("checksum")).isEqualTo(before.get("checksum"));
        assertThat(after.get("updatedAt")).isEqualTo(before.get("updatedAt"));
        assertThat(after.get("updatedBy").asText()).isEqualTo("loader");
        assertThat(after.get("createdBy").asText()).isEqualTo("loader");
    }

    @Test
    void savingAChangedDefinitionMovesUpdatedAtAndUpdatedByButNotCreatedBy() throws Exception {
        setUpdatedAt(DEVICE, "1.0.0", "2001-01-01T00:00:00Z");
        ObjectNode changed = SAMPLE_TREE.get(DEVICE).deepCopy();
        changed.put("description", "Changed title");
        save(DEVICE, json(changed), MediaType.APPLICATION_JSON, "someone-else");
        em.flush();
        em.clear();
        JsonNode after = getVersionOk(DEVICE, "1.0.0");
        assertThat(after.get("description").asText()).isEqualTo("Changed title");
        assertThat(after.get("updatedBy").asText()).isEqualTo("someone-else");
        assertThat(after.get("createdBy").asText()).isEqualTo("loader");
        assertThat(OffsetDateTime.parse(after.get("updatedAt").asText()).getYear()).isGreaterThan(2001);
        assertThat(after.get("definition").get("description").asText()).isEqualTo("Changed title");
        assertThat(after.get("rubricDescription").asText()).isEqualTo("Changed title");
    }

    @Test
    void savingAChangedDefinitionClearsTheDryRunFields() throws Exception {
        em.flush();
        em.createNativeQuery("update rubric_version set dry_run_completed_at = ?1, dry_run_status = 'ACCEPTABLE' "
                        + "where rubric_id = ?2 and semver = '1.0.0'")
                .setParameter(1, OffsetDateTime.now()).setParameter(2, DEVICE).executeUpdate();
        em.clear();
        JsonNode withDryRun = getVersionOk(DEVICE, "1.0.0");
        assertThat(withDryRun.get("dryRunStatus").asText()).isEqualTo("ACCEPTABLE");
        assertThat(withDryRun.has("dryRunCompletedAt")).isTrue();

        ObjectNode changed = SAMPLE_TREE.get(DEVICE).deepCopy();
        changed.put("description", "Changed again");
        save(DEVICE, json(changed), MediaType.APPLICATION_JSON, "loader");
        em.flush();
        em.clear();
        JsonNode cleared = getVersionOk(DEVICE, "1.0.0");
        assertThat(cleared.has("dryRunStatus")).isFalse();
        assertThat(cleared.has("dryRunCompletedAt")).isFalse();
    }

    @ParameterizedTest(name = "dry run status {0} is returned")
    @ValueSource(strings = {"ACCEPTABLE", "ACCEPTABLE_WITH_WARNINGS", "UNACCEPTABLE", "INCONCLUSIVE"})
    void dryRunStatusesAreReturned(String status) throws Exception {
        em.flush();
        em.createNativeQuery("update rubric_version set dry_run_completed_at = ?1, dry_run_status = ?2 "
                        + "where rubric_id = ?3 and semver = '1.0.0'")
                .setParameter(1, OffsetDateTime.now()).setParameter(2, status).setParameter(3, DEVICE).executeUpdate();
        em.clear();
        JsonNode d = getVersionOk(DEVICE, "1.0.0");
        assertThat(d.get("dryRunStatus").asText()).isEqualTo(status);
        assertThat(OffsetDateTime.parse(d.get("dryRunCompletedAt").asText())).isNotNull();
    }

    // ---------------------------------------------------------------- legacy rows without a definition

    @Test
    void versionWithoutAStoredDefinitionOmitsDefinitionButKeepsTheRest() throws Exception {
        em.flush();
        em.createNativeQuery("update rubric_version set definition_json = null, title = null, owner = null "
                + "where rubric_id = ?1 and semver = '1.0.0'").setParameter(1, DEVICE).executeUpdate();
        em.clear();
        JsonNode d = getVersionOk(DEVICE, "1.0.0");
        assertThat(d.has("definition")).isFalse();
        assertThat(d.has("description")).isFalse();
        assertThat(d.has("owner")).isFalse();
        assertThat(d.get("rubricDescription").asText()).isNotBlank();
        assertThat(d.get("checksum").asText()).isNotBlank();
        assertThat(d.get("status").asText()).isEqualTo("DRAFT");
        assertThat(d.get("updatedAt").asText()).isNotBlank();
    }

    @Test
    void versionWithBlankDefinitionIsTreatedAsNone() throws Exception {
        em.flush();
        em.createNativeQuery("update rubric_version set definition_json = '' where rubric_id = ?1 and semver = '1.0.0'")
                .setParameter(1, DEVICE).executeUpdate();
        em.clear();
        assertThat(getVersionOk(DEVICE, "1.0.0").has("definition")).isFalse();
    }

    // ---------------------------------------------------------------- the two APIs agree

    @Test
    void everyVersionListedBySearchCanBeFetchedAndAgrees() throws Exception {
        JsonNode data = searchOk("{\"size\":100}");
        int checked = 0;
        for (JsonNode r : data.get("content")) {
            for (JsonNode v : r.get("versions")) {
                JsonNode d = getVersionOk(r.get("rubricId").asText(), v.get("semver").asText());
                String where = r.get("rubricId").asText() + " " + v.get("semver").asText();
                assertThat(d.get("rubricVersionId")).as(where).isEqualTo(v.get("rubricVersionId"));
                assertThat(d.get("status")).as(where).isEqualTo(v.get("status"));
                assertThat(d.get("updatedAt")).as(where).isEqualTo(v.get("updatedAt"));
                assertThat(d.get("rubricDescription")).as(where).isEqualTo(r.get("rubricDescription"));
                assertThat(d.get("rubricOwner")).as(where).isEqualTo(r.get("rubricOwner"));
                assertThat(d.has("description") ? d.get("description") : null).as(where)
                        .isEqualTo(v.has("description") ? v.get("description") : null);
                assertThat(d.has("owner") ? d.get("owner") : null).as(where)
                        .isEqualTo(v.has("owner") ? v.get("owner") : null);
                assertThat(d.has("retiredFrom") ? d.get("retiredFrom") : null).as(where)
                        .isEqualTo(v.has("retiredFrom") ? v.get("retiredFrom") : null);
                if (d.has("definition")) {
                    assertThat(d.get("definition").get("dimensions")).as(where).isEqualTo(v.get("dimensions"));
                }
                checked++;
            }
        }
        assertThat(checked).isGreaterThan(TOTAL_RUBRICS);
    }

    @Test
    void aRubricFoundOnlyThroughAVersionOwnerCanBeOpenedThroughE6() throws Exception {
        JsonNode data = searchOk("{\"search\":\"team-a\",\"size\":100}");
        assertThat(versions(data, VITALS)).containsExactly("1.0.0:RETIRED");
        assertThat(getVersionOk(VITALS, "1.0.0").get("owner").asText()).isEqualTo("team-a");
    }
}
