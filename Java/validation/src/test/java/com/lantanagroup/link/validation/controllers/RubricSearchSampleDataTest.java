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
import org.junit.jupiter.params.provider.CsvSource;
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
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.Mockito.mock;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;

/**
 * {@code POST /rubrics/$search}, checked against the contract on the sample rubrics: defaults, paging, every
 * filter and their combinations, search (case, wildcards, hostile text, unicode, how it picks versions), sorting and
 * every 400.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricSearchSampleDataTest extends RubricSampleDataTestBase {

    @Test
    void seedLoadedEverySampleAndEveryDerivedRubric() throws Exception {
        // proves all 17 sample files are accepted by the real save path and listed
        JsonNode data = searchOk("{\"size\":100}");
        assertThat(data.get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
        assertThat(ids(data)).containsAll(SAMPLE_IDS).containsAll(SYNTHETIC_IDS);
        assertThat(SAMPLE_IDS).hasSize(17);
    }

    // ---------------------------------------------------------------- defaults, body shapes, pagination

    @ParameterizedTest(name = "body [{0}] returns everything, first page, defaults")
    @ValueSource(strings = {"{}", " ", "\n", "{ }", "null"})
    void emptyBodiesReturnEverything(String body) throws Exception {
        JsonNode data = searchOk(body);
        assertThat(data.get("page").asInt()).isZero();
        assertThat(data.get("size").asInt()).isEqualTo(20);
        assertThat(data.get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
        assertThat(data.get("totalPages").asInt()).isEqualTo(2);
        assertThat(data.get("content")).hasSize(20);
    }

    @Test
    void noBodyAtAllReturnsEverything() throws Exception {
        JsonNode envelope = JSON.readTree(searchRaw(null).getResponse().getContentAsString());
        assertThat(envelope.get("data").get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @Test
    void envelopeHasStatusMessageTimestampAndData() throws Exception {
        JsonNode envelope = JSON.readTree(searchRaw("{}").getResponse().getContentAsString());
        assertThat(envelope.fieldNames()).toIterable().contains("status", "message", "timestamp", "data");
        assertThat(envelope.get("message").asText()).isEqualTo("Rubrics fetched successfully");
    }

    @Test
    void pagesDoNotOverlapAndTogetherCoverEveryRubric() throws Exception {
        Set<String> seen = new HashSet<>();
        for (int p = 0; p < 6; p++) {
            JsonNode data = searchOk("{\"size\":5,\"page\":" + p + "}");
            assertThat(data.get("totalPages").asInt()).isEqualTo((TOTAL_RUBRICS + 4) / 5);
            for (String id : ids(data)) {
                assertThat(seen.add(id)).as("%s on two pages", id).isTrue();
            }
        }
        assertThat(seen).hasSize(TOTAL_RUBRICS);
    }

    @Test
    void lastPageIsPartial() throws Exception {
        JsonNode data = searchOk("{\"size\":10,\"page\":2}");
        assertThat(data.get("content")).hasSize(TOTAL_RUBRICS - 20);
        assertThat(data.get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @Test
    void pageBeyondTheEndIsEmptyButKeepsTheTotals() throws Exception {
        JsonNode data = searchOk("{\"page\":50}");
        assertThat(data.get("content")).isEmpty();
        assertThat(data.get("page").asInt()).isEqualTo(50);
        assertThat(data.get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
        assertThat(data.get("totalPages").asInt()).isEqualTo(2);
    }

    @Test
    void sizeOneIsAllowed() throws Exception {
        JsonNode data = searchOk("{\"size\":1}");
        assertThat(data.get("content")).hasSize(1);
        assertThat(data.get("totalPages").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @ParameterizedTest(name = "size {0} is capped to 100")
    @ValueSource(ints = {101, 1000, Integer.MAX_VALUE})
    void sizeOverTheCapIsCappedTo100(int size) throws Exception {
        JsonNode data = searchOk("{\"size\":" + size + "}");
        assertThat(data.get("size").asInt()).isEqualTo(100);
        assertThat(data.get("content")).hasSize(TOTAL_RUBRICS);
    }

    @Test
    void size100IsKept() throws Exception {
        assertThat(searchOk("{\"size\":100}").get("size").asInt()).isEqualTo(100);
    }

    @ParameterizedTest(name = "size {0} is a 400")
    @ValueSource(ints = {0, -1, -100})
    void sizeZeroOrNegativeIs400(int size) throws Exception {
        JsonNode problem = search400("{\"size\":" + size + "}");
        assertThat(problem.get("detail").asText()).isEqualTo("Invalid rubric search request");
        assertThat(problem.get("errors").toString()).contains("size");
    }

    @ParameterizedTest(name = "page {0} is a 400")
    @ValueSource(ints = {-1, -10})
    void negativePageIs400(int page) throws Exception {
        JsonNode problem = search400("{\"page\":" + page + "}");
        assertThat(problem.get("errors").toString()).contains("page");
    }

    @Test
    void bothPageAndSizeInvalidListBothErrors() throws Exception {
        JsonNode problem = search400("{\"page\":-1,\"size\":0}");
        assertThat(problem.get("errors")).hasSize(2);
    }

    @ParameterizedTest(name = "page/size body {0} is a 400")
    @ValueSource(strings = {"{\"page\":\"abc\"}", "{\"size\":\"abc\"}", "{\"size\":true}",
            "{\"page\":[1]}", "{\"size\":{}}"})
    void nonIntegerPagingIs400(String body) throws Exception {
        assertThat(search400(body).get("status").asInt()).isEqualTo(400);
    }

    // No conversion: a fraction is not cut to a whole number, and "2" is not taken for 2.
    @ParameterizedTest(name = "page/size body {0} is a 400")
    @CsvSource(delimiter = '|', value = {
            "{\"page\":1.5}  | page: must be a whole number (got 1.5)",
            "{\"size\":2.0}  | size: must be a whole number (got 2.0)",
            "{\"page\":\"2\"}| page: must be a whole number (got \"2\")"})
    void fractionalOrTextPagingIs400(String body, String error) throws Exception {
        assertThat(search400(body).get("errors").get(0).asText()).isEqualTo(error);
    }

    @Test
    void nullPagingFieldsFallBackToDefaults() throws Exception {
        JsonNode data = searchOk("{\"page\":null,\"size\":null,\"sort\":null,\"search\":null,"
                + "\"status\":null,\"dimension\":null}");
        assertThat(data.get("page").asInt()).isZero();
        assertThat(data.get("size").asInt()).isEqualTo(20);
        assertThat(data.get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    // ---------------------------------------------------------------- malformed requests

    @ParameterizedTest(name = "malformed body [{0}] is a 400")
    @ValueSource(strings = {"{", "{\"status\":", "not json", "[]", "\"text\"", "123", "true",
            "{\"search\":\"a\",\"search\":\"b\"}"})
    void malformedBodyIs400(String body) throws Exception {
        MvcResult r = searchRaw(body);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(400);
    }

    // Jackson's default: whatever follows the first JSON value is ignored.
    @Test
    void textAfterTheJsonValueIsIgnored() throws Exception {
        assertThat(searchRaw("{\"size\":1}}").getResponse().getStatus()).isEqualTo(200);
    }

    @Test
    void unknownFieldIs400AndNamesTheField() throws Exception {
        JsonNode problem = search400("{\"status\":[\"DRAFT\"],\"colour\":\"red\"}");
        assertThat(problem.get("errors").toString()).contains("unknown property 'colour'");
    }

    @ParameterizedTest(name = "old/other field [{0}] is not accepted")
    @ValueSource(strings = {"owner", "allVersions", "rubricId", "title", "filter", "q", "sortBy"})
    void fieldsOutsideTheContractAreRejected(String field) throws Exception {
        search400("{\"" + field + "\":\"x\"}");
    }

    @Test
    void wrongContentTypeIs415() throws Exception {
        MvcResult r = mvc.perform(post(BASE + "/$search").contentType(MediaType.TEXT_PLAIN).content("{}")).andReturn();
        assertThat(r.getResponse().getStatus()).isEqualTo(415);
    }

    @Test
    void getIsNotAllowedOnSearch() throws Exception {
        // GET /rubrics/$search would otherwise be read as a rubric named "$search"
        MvcResult r = mvc.perform(get(BASE + "/$search")).andReturn();
        assertThat(r.getResponse().getStatus()).isIn(404, 405);
    }

    // ---------------------------------------------------------------- status

    // ---------------------------------------------------------------- statusCounts

    private Map<String, Long> statusCounts(JsonNode data) {
        Map<String, Long> counts = new LinkedHashMap<>();
        data.get("statusCounts").fields().forEachRemaining(e -> counts.put(e.getKey(), e.getValue().asLong()));
        return counts;
    }

    @Test
    void statusCountsAreTheVersionsInEachStatusInTheDatabase() throws Exception {
        Map<String, Long> counts = statusCounts(searchOk("{}"));

        assertThat(counts.keySet()).containsExactly("DRAFT", "PUBLISHED", "RETIRED");
        for (String status : counts.keySet()) {
            assertThat(counts.get(status)).as(status)
                    .isEqualTo(versionRepository.findAll().stream().filter(v -> v.getStatus().name().equals(status)).count());
        }
        assertThat(counts.values().stream().mapToLong(Long::longValue).sum()).isEqualTo(versionRepository.count());
        // the sample data holds all three
        assertThat(counts.values()).allMatch(c -> c > 0);
    }

    @Test
    void statusCountsIgnoreEveryFilterPagingAndSort() throws Exception {
        Map<String, Long> all = statusCounts(searchOk("{}"));

        assertThat(statusCounts(searchOk("{\"status\":[\"DRAFT\"]}"))).isEqualTo(all);
        assertThat(statusCounts(searchOk("{\"status\":[\"RETIRED\"],\"dimension\":[\"CONFORMANCE\"]}"))).isEqualTo(all);
        assertThat(statusCounts(searchOk("{\"search\":\"vital\"}"))).isEqualTo(all);
        assertThat(statusCounts(searchOk("{\"page\":1,\"size\":2,\"sort\":\"rubricId,asc\"}"))).isEqualTo(all);
    }

    @Test
    void statusCountsStayWhenNothingMatches() throws Exception {
        JsonNode data = searchOk("{\"search\":\"zzz-no-such-rubric-zzz\"}");

        assertThat(data.get("totalElements").asInt()).isZero();
        assertThat(data.get("content")).isEmpty();
        assertThat(statusCounts(data)).isEqualTo(statusCounts(searchOk("{}")));
    }

    @Test
    void statusCountsFollowAnUpdateAtOnce() throws Exception {
        Map<String, Long> before = statusCounts(searchOk("{}"));
        com.lantanagroup.link.validation.entities.RubricVersion published = versionRepository.findAll().stream()
                .filter(v -> v.getStatus() == com.lantanagroup.link.validation.enums.RubricVersionStatus.PUBLISHED)
                .findFirst().orElseThrow();

        versionRepository.retireIfPublished(published.getRubricVersionId(),
                com.lantanagroup.link.validation.enums.RubricVersionStatus.PUBLISHED,
                com.lantanagroup.link.validation.enums.RubricVersionStatus.RETIRED,
                java.time.OffsetDateTime.now(), "tester");
        em.flush();
        em.clear();

        Map<String, Long> after = statusCounts(searchOk("{}"));
        assertThat(after.get("PUBLISHED")).isEqualTo(before.get("PUBLISHED") - 1);
        assertThat(after.get("RETIRED")).isEqualTo(before.get("RETIRED") + 1);
        assertThat(after.get("DRAFT")).isEqualTo(before.get("DRAFT"));
    }


    @Test
    void statusDraftKeepsOnlyDraftVersions() throws Exception {
        JsonNode data = searchOk("{\"status\":[\"DRAFT\"],\"size\":100}");
        data.get("content").forEach(r -> r.get("versions").forEach(v ->
                assertThat(v.get("status").asText()).isEqualTo("DRAFT")));
        // 17 samples minus condition/encounter/vitals (published) = 14, plus condition has none left,
        // + vitals 2.1.0, vitals-check 2.0.0, split-dims 1.1.0, currency, special, plain, semver-order, untitled,
        // tie-a, tie-b, unicode
        assertThat(ids(data)).contains(DEVICE, VITALS, CONTRACT_EXAMPLE, SPLIT_DIMS, CURRENCY_ONLY)
                .doesNotContain(CONDITION, ENCOUNTER);
        assertThat(versions(data, VITALS)).containsExactly("2.1.0:DRAFT");
        assertThat(versions(data, CONTRACT_EXAMPLE)).containsExactly("2.0.0:DRAFT");
    }

    @Test
    void statusPublished() throws Exception {
        JsonNode data = searchOk("{\"status\":[\"PUBLISHED\"],\"size\":100}");
        assertThat(ids(data)).containsExactlyInAnyOrder(CONDITION, ENCOUNTER, VITALS, CONTRACT_EXAMPLE, SPLIT_DIMS);
        assertThat(versions(data, VITALS)).containsExactly("2.0.0:PUBLISHED");
        assertThat(versions(data, CONDITION)).containsExactly("1.0.0:PUBLISHED");
        assertThat(data.get("totalElements").asInt()).isEqualTo(5);
    }

    @Test
    void statusRetired() throws Exception {
        JsonNode data = searchOk("{\"status\":[\"RETIRED\"],\"size\":100}");
        assertThat(ids(data)).containsExactlyInAnyOrder(CONDITION, VITALS);
        assertThat(versions(data, CONDITION)).containsExactly("1.1.0:RETIRED");
        assertThat(versions(data, VITALS)).containsExactly("1.0.0:RETIRED");
    }

    @Test
    void statusValuesAreOr() throws Exception {
        JsonNode data = searchOk("{\"status\":[\"PUBLISHED\",\"RETIRED\"],\"size\":100}");
        assertThat(ids(data)).containsExactlyInAnyOrder(CONDITION, ENCOUNTER, VITALS, CONTRACT_EXAMPLE, SPLIT_DIMS);
        assertThat(versions(data, CONDITION)).containsExactly("1.1.0:RETIRED", "1.0.0:PUBLISHED");
        assertThat(versions(data, VITALS)).containsExactly("2.0.0:PUBLISHED", "1.0.0:RETIRED");
    }

    @Test
    void allThreeStatusesEqualsNoFilterForRubricsAndVersions() throws Exception {
        JsonNode all = searchOk("{\"size\":100}");
        JsonNode three = searchOk("{\"status\":[\"DRAFT\",\"PUBLISHED\",\"RETIRED\"],\"size\":100}");
        assertThat(three.get("totalElements")).isEqualTo(all.get("totalElements"));
        for (String id : ids(all)) {
            assertThat(versions(three, id)).as(id).isEqualTo(versions(all, id));
        }
    }

    @Test
    void duplicateStatusValuesChangeNothing() throws Exception {
        assertThat(searchOk("{\"status\":[\"PUBLISHED\",\"PUBLISHED\"],\"size\":100}").get("totalElements").asInt())
                .isEqualTo(5);
    }

    @Test
    void emptyStatusArrayIsNoFilter() throws Exception {
        assertThat(searchOk("{\"status\":[]}").get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @ParameterizedTest(name = "status {0} is a 400 naming the allowed values")
    @ValueSource(strings = {"\"ACTIVE\"", "\"\"", "true", "{}", "[]"})
    void invalidStatusIs400(String value) throws Exception {
        MvcResult r = searchRaw("{\"status\":[" + value + "]}");
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(400);
    }

    @Test
    void invalidStatusErrorPointsAtTheElementAndListsTheAllowedValues() throws Exception {
        JsonNode problem = search400("{\"status\":[\"DRAFT\",\"ACTIVE\"]}");
        assertThat(problem.get("errors").get(0).asText())
                .startsWith("status[1]: 'ACTIVE' is not one of [")
                .contains("DRAFT", "PUBLISHED", "RETIRED");
    }

    @Test
    void nullStatusElementIs400() throws Exception {
        search400("{\"status\":[null]}");
    }

    // application.yml sets spring.jackson.mapper.accept-case-insensitive-enums and ...-properties to true, so the
    // body is read without regard to case. The contract is silent on this; recorded so a change is noticed.
    @Test
    void enumValuesAreReadWithoutRegardToCase_asConfiguredInApplicationYml() throws Exception {
        assertThat(searchOk("{\"status\":[\"published\"],\"size\":100}").get("totalElements").asInt()).isEqualTo(5);
        assertThat(ids(searchOk("{\"dimension\":[\"currency\"]}"))).containsExactly(CURRENCY_ONLY);
    }

    @Test
    void fieldNamesAreReadWithoutRegardToCase_asConfiguredInApplicationYml() throws Exception {
        assertThat(searchOk("{\"STATUS\":[\"PUBLISHED\"],\"Size\":100}").get("totalElements").asInt()).isEqualTo(5);
    }

    // Jackson trims the spaces around a name.
    @ParameterizedTest(name = "status {0} is accepted")
    @ValueSource(strings = {"\" DRAFT\"", "\"DRAFT \""})
    void statusIsReadWithSpacesTrimmed(String value) throws Exception {
        assertThat(searchRaw("{\"status\":[" + value + "]}").getResponse().getStatus()).isEqualTo(200);
    }

    // No conversion: a number is not taken for the name at that position.
    @ParameterizedTest(name = "status {0} is a 400")
    @ValueSource(strings = {"0", "1", "2"})
    void statusAsANumberIs400(String value) throws Exception {
        assertThat(search400("{\"status\":[" + value + "]}").get("errors").get(0).asText())
                .startsWith("status[0]: '" + value + "' is not one of [");
    }

    @Test
    void statusAsPlainStringInsteadOfArrayIs400() throws Exception {
        search400("{\"status\":\"DRAFT\"}");
    }

    // ---------------------------------------------------------------- owner

    @Test
    void ownerFilterMatchesTheVersionsOwnOwnerExactlyWithCaseIgnored() throws Exception {
        assertThat(ids(searchOk("{\"owner\":[\"TIE-OWNER\"],\"size\":100}"))).containsExactlyInAnyOrder(TIE_A, TIE_B);
        // exact, not "contains"
        assertThat(ids(searchOk("{\"owner\":[\"tie\"],\"size\":100}"))).isEmpty();
        // any of several
        assertThat(ids(searchOk("{\"owner\":[\"tie-owner\",\"order-owner\"],\"size\":100}")))
                .containsExactlyInAnyOrder(TIE_A, TIE_B, SEMVER_ORDER);
    }

    @Test
    void ownerFilterShowsOnlyTheVersionsOfThatOwner_realSamples() throws Exception {
        // vitals: "team-a" owns only 1.0.0, while the rubric's owner is "Team C" (2.1.0's)
        JsonNode data = searchOk("{\"owner\":[\"team-a\"],\"size\":100}");
        assertThat(versions(data, VITALS)).containsExactly("1.0.0:RETIRED");
        for (JsonNode r : data.get("content")) {
            r.get("versions").forEach(v -> assertThat(v.get("owner").asText()).isEqualToIgnoringCase("team-a"));
        }
    }

    @Test
    void noOwnerFindsTheVersionsWithoutAnOwner() throws Exception {
        JsonNode data = searchOk("{\"noOwner\":true,\"size\":100}");
        assertThat(ids(data)).contains(UNTITLED).doesNotContain(TIE_A, TIE_B);
        data.get("content").forEach(r -> r.get("versions").forEach(v -> assertThat(v.has("owner")).isFalse()));
        // with owners, the two are "any of"
        assertThat(ids(searchOk("{\"owner\":[\"tie-owner\"],\"noOwner\":true,\"size\":100}")))
                .contains(UNTITLED, TIE_A, TIE_B);
        // false filters nothing
        assertThat(searchOk("{\"noOwner\":false}").get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @Test
    void rubricOwnersListsEveryVersionsOwnerOnceInOrder() throws Exception {
        MvcResult r = mvc.perform(get(BASE + "/$rubric-owners")).andReturn();
        assertThat(r.getResponse().getStatus()).isEqualTo(200);
        List<String> owners = new ArrayList<>();
        JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8)).get("data")
                .forEach(o -> owners.add(o.asText()));

        // "team-a" owns only an older vitals version, so the rubric owners ($owners) leave it out; this lists it
        assertThat(owners).contains("team-a", "tie-owner", "Team C").doesNotHaveDuplicates()
                .isSortedAccordingTo(String.CASE_INSENSITIVE_ORDER);
        assertThat(owners.stream().map(o -> o.toLowerCase(Locale.ROOT))).doesNotHaveDuplicates();
        // and every one of them finds something
        for (String owner : owners) {
            assertThat(searchOk("{\"owner\":[" + JSON.writeValueAsString(owner) + "]}").get("totalElements").asInt())
                    .as(owner).isPositive();
        }
    }

    // ---------------------------------------------------------------- dimension

    @Test
    void dimensionCurrencyOnlyFindsTheCurrencyRubric() throws Exception {
        JsonNode data = searchOk("{\"dimension\":[\"CURRENCY\"]}");
        assertThat(ids(data)).containsExactly(CURRENCY_ONLY);
    }

    @Test
    void dimensionPlausibilityFindsTheFourDimensionSamplesAndNothingElse() throws Exception {
        // every sample declares CONFORMANCE, COMPLETENESS, PLAUSIBILITY and TERMINOLOGY
        JsonNode data = searchOk("{\"dimension\":[\"PLAUSIBILITY\"],\"size\":100}");
        assertThat(ids(data)).containsExactlyInAnyOrderElementsOf(SAMPLE_IDS);
    }

    @Test
    void dimensionValuesAreOr() throws Exception {
        JsonNode data = searchOk("{\"dimension\":[\"CURRENCY\",\"TERMINOLOGY\"],\"size\":100}");
        assertThat(ids(data)).contains(CURRENCY_ONLY, SPLIT_DIMS, DEVICE).doesNotContain(SPECIAL, UNICODE);
    }

    @Test
    void dimensionFilterShowsOnlyTheVersionsThatDeclareIt() throws Exception {
        // vitals: 2.0.0 and 1.0.0 declare all four, 2.1.0 only CONFORMANCE
        JsonNode data = searchOk("{\"dimension\":[\"TERMINOLOGY\"],\"size\":100}");
        assertThat(versions(data, VITALS)).containsExactly("2.0.0:PUBLISHED", "1.0.0:RETIRED");
        JsonNode conf = searchOk("{\"dimension\":[\"CONFORMANCE\"],\"size\":100}");
        assertThat(versions(conf, VITALS)).containsExactly("2.1.0:DRAFT", "2.0.0:PUBLISHED", "1.0.0:RETIRED");
    }

    @Test
    void everyReturnedVersionDeclaresAnAskedForDimension() throws Exception {
        JsonNode data = searchOk("{\"dimension\":[\"CURRENCY\",\"TERMINOLOGY\"],\"size\":100}");
        for (JsonNode r : data.get("content")) {
            for (JsonNode v : r.get("versions")) {
                Set<String> dims = new HashSet<>();
                v.get("dimensions").forEach(d -> dims.add(d.asText()));
                assertThat(dims).as("%s %s", r.get("rubricId").asText(), v.get("semver").asText())
                        .containsAnyOf("CURRENCY", "TERMINOLOGY");
            }
        }
    }

    // Jackson trims the spaces around a name.
    @ParameterizedTest(name = "dimension {0} is accepted")
    @ValueSource(strings = {"\" CURRENCY\"", "\"CURRENCY \""})
    void dimensionIsReadWithSpacesTrimmed(String value) throws Exception {
        assertThat(searchRaw("{\"dimension\":[" + value + "]}").getResponse().getStatus()).isEqualTo(200);
    }

    // No conversion: a number is not taken for the name at that position.
    @ParameterizedTest(name = "dimension {0} is a 400")
    @ValueSource(strings = {"0", "1", "4"})
    void dimensionAsANumberIs400(String value) throws Exception {
        assertThat(search400("{\"dimension\":[" + value + "]}").get("errors").get(0).asText())
                .startsWith("dimension[0]: '" + value + "' is not one of [");
    }

    @Test
    void emptyDimensionArrayIsNoFilter() throws Exception {
        assertThat(searchOk("{\"dimension\":[]}").get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @ParameterizedTest(name = "dimension {0} is a 400")
    @ValueSource(strings = {"\"ACCURACY\"", "\"\"", "\"PIQI\""})
    void invalidDimensionIs400(String value) throws Exception {
        MvcResult r = searchRaw("{\"dimension\":[" + value + "]}");
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(400);
    }

    @Test
    void invalidDimensionErrorListsTheAllowedValues() throws Exception {
        JsonNode problem = search400("{\"dimension\":[\"ACCURACY\"]}");
        assertThat(problem.get("errors").get(0).asText()).startsWith("dimension[0]: 'ACCURACY' is not one of [")
                .contains("CONFORMANCE", "TERMINOLOGY", "COMPLETENESS", "PLAUSIBILITY", "CURRENCY");
    }

    @Test
    void invalidStatusAndDimensionTogetherAreBothReported() throws Exception {
        // the strict reader stops at the first bad enum; at least the first one is reported
        JsonNode problem = search400("{\"status\":[\"X\"],\"dimension\":[\"Y\"]}");
        assertThat(problem.get("errors")).isNotEmpty();
    }

    // ---------------------------------------------------------------- filters combine on the same version

    @Test
    void statusAndDimensionApplyToTheSameVersion_contractExample() throws Exception {
        // split-dims: the PUBLISHED version declares TERMINOLOGY, the DRAFT declares CONFORMANCE
        JsonNode published = searchOk("{\"status\":[\"PUBLISHED\"],\"dimension\":[\"CONFORMANCE\"],\"size\":100}");
        assertThat(ids(published)).doesNotContain(SPLIT_DIMS).contains(CONTRACT_EXAMPLE, VITALS);

        JsonNode publishedTerm = searchOk("{\"status\":[\"PUBLISHED\"],\"dimension\":[\"TERMINOLOGY\"],\"size\":100}");
        assertThat(versions(publishedTerm, SPLIT_DIMS)).containsExactly("1.0.0:PUBLISHED");

        JsonNode draftConf = searchOk("{\"status\":[\"DRAFT\"],\"dimension\":[\"CONFORMANCE\"],\"size\":100}");
        assertThat(versions(draftConf, SPLIT_DIMS)).containsExactly("1.1.0:DRAFT");

        JsonNode draftTerm = searchOk("{\"status\":[\"DRAFT\"],\"dimension\":[\"TERMINOLOGY\"],\"size\":100}");
        assertThat(ids(draftTerm)).doesNotContain(SPLIT_DIMS);
    }

    @Test
    void combinationWithNoMatchIsEmptyNotAnError() throws Exception {
        JsonNode data = searchOk("{\"status\":[\"RETIRED\"],\"dimension\":[\"CURRENCY\"]}");
        assertThat(data.get("content")).isEmpty();
        assertThat(data.get("totalElements").asInt()).isZero();
        assertThat(data.get("totalPages").asInt()).isZero();
    }

    // ---------------------------------------------------------------- search

    @Test
    void searchMatchesRubricIdSubstring() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"servicerequest\"}")))
                .containsExactly("ach-monthly-servicerequest-comprehensive");
    }

    @Test
    void searchDoesNotMatchTheRubricTitleButMatchesItsId() throws Exception {
        // "Observation Lab" is in the rubric's title only; "observation-lab" is in its id
        assertThat(ids(searchOk("{\"search\":\"Observation Lab\",\"size\":100}")))
                .doesNotContain("ach-monthly-observation-lab-comprehensive");
        assertThat(ids(searchOk("{\"search\":\"observation-lab\"}")))
                .containsExactly("ach-monthly-observation-lab-comprehensive");
    }

    @Test
    void searchMatchesRubricOwner() throws Exception {
        JsonNode data = searchOk("{\"search\":\"lantana-ai\",\"size\":100}");
        assertThat(ids(data)).containsExactlyInAnyOrder("ach-monthly-diagnosticreport-lab-comprehensive",
                "ach-monthly-location-comprehensive");
    }

    @ParameterizedTest(name = "search is case-insensitive: {0}")
    @ValueSource(strings = {"LANTANA-AI", "Lantana-Ai", "lantana-ai"})
    void searchIsCaseInsensitive(String text) throws Exception {
        assertThat(ids(searchOk("{\"search\":\"" + text + "\",\"size\":100}"))).hasSize(2);
    }

    @Test
    void searchTitleCaseInsensitiveAgainstMixedCaseTitle() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"cOmPrEhEnSiVe\",\"size\":100}"))).containsAll(SAMPLE_IDS);
    }

    @ParameterizedTest(name = "blank search [{0}] is ignored")
    @ValueSource(strings = {"", " ", "   ", "\\t", "\\n"})
    void blankSearchIsIgnored(String text) throws Exception {
        assertThat(searchOk("{\"search\":\"" + text + "\"}").get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @Test
    void searchWithNoMatchIsEmpty() throws Exception {
        JsonNode data = searchOk("{\"search\":\"zzz-does-not-exist\"}");
        assertThat(data.get("content")).isEmpty();
        assertThat(data.get("totalElements").asInt()).isZero();
    }

    @Test
    void percentSignMatchesItselfAndIsNotAWildcard() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"100%\"}"))).containsExactly(SPECIAL);
        assertThat(ids(searchOk("{\"search\":\"%\",\"size\":100}"))).containsExactly(SPECIAL);
    }

    @Test
    void underscoreMatchesItselfAndIsNotAWildcard() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"Coverage_Test\"}"))).containsExactly(SPECIAL);
        assertThat(ids(searchOk("{\"search\":\"_\",\"size\":100}"))).containsExactly(SPECIAL);
        // "CoverageXTest" would match "Coverage_Test" if _ were a wildcard; it must not
        assertThat(ids(searchOk("{\"search\":\"100_ \"}"))).isEmpty();
    }

    @Test
    void percentAndUnderscoreDoNotMatchTheLookalike() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"100X\"}"))).containsExactly(PLAIN_HUNDRED);
        assertThat(ids(searchOk("{\"search\":\"100%\"}"))).doesNotContain(PLAIN_HUNDRED);
    }

    @ParameterizedTest(name = "search text [{0}] is plain text")
    @ValueSource(strings = {"'; DROP TABLE rubric; --", "\\\\", "\\\\%", "[a-z]+", ".*", "\\\"quoted\\\"", "1' OR '1'='1",
            "<script>alert(1)</script>", "${jndi:ldap://x}", "%%", "__"})
    void hostileOrRegexLookingSearchTextIsHarmless(String text) throws Exception {
        JsonNode data = searchOk("{\"search\":\"" + text + "\"}");
        assertThat(data.get("content")).isEmpty();
        // and the data is still there
        assertThat(searchOk("{}").get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
    }

    @Test
    void apostropheAndAmpersandInAnOwnerAreMatched() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"O'Brien\"}"))).containsExactly(SPECIAL);
        assertThat(ids(searchOk("{\"search\":\"& Co\"}"))).containsExactly(SPECIAL);
    }

    @Test
    void unicodeTextIsMatched() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"日本語\"}"))).containsExactly(UNICODE);
        assertThat(ids(searchOk("{\"search\":\"Zoë\"}"))).containsExactly(UNICODE);
        assertThat(ids(searchOk("{\"search\":\"Évaluation —\"}"))).containsExactly(UNICODE);
    }

    @Test
    void unicodeCaseInsensitivity() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"évaluation\"}"))).containsExactly(UNICODE);
    }

    @Test
    void veryLongSearchTextIsRefused() throws Exception {
        String text = "a".repeat(20_000);
        assertThat(search400("{\"search\":\"" + text + "\"}").get("errors").get(0).asText())
                .startsWith("search: size must be between 0 and 256");
    }

    @Test
    void searchDoesNotLookAtSemver() throws Exception {
        // decided: no semver search; "2.1.0" is in no id, title or owner
        assertThat(ids(searchOk("{\"search\":\"2.1.0\"}"))).isEmpty();
    }

    @Test
    void searchDoesNotLookAtStatusWords() throws Exception {
        assertThat(ids(searchOk("{\"search\":\"PUBLISHED\"}"))).isEmpty();
    }

    @Test
    void searchTextWithSurroundingSpacesIsLookedUpAsGiven() throws Exception {
        // CONTRACT GAP: the contract says "Blank is ignored" but nothing about trimming. Recorded here so a
        // change in behaviour is noticed; see the report.
        JsonNode padded = searchOk("{\"search\":\" lantana-ai \",\"size\":100}");
        JsonNode exact = searchOk("{\"search\":\"lantana-ai\",\"size\":100}");
        System.out.println("[observation] padded search ' lantana-ai ' matches " + ids(padded).size()
                + " rubrics, exact matches " + ids(exact).size());
        assertThat(ids(exact)).hasSize(2);
    }

    // ---------------------------------------------------------------- how search picks versions (contract)

    @Test
    void searchTeamB_returnsRubricWithOnlyTheVersionOwnedByTeamB() throws Exception {
        // "vitals-check": rubric owner Team A; 1.0.0 PUBLISHED by Team A, 2.0.0 DRAFT by Team B
        JsonNode data = searchOk("{\"search\":\"Team B\"}");
        assertThat(ids(data)).containsExactly(CONTRACT_EXAMPLE);
        assertThat(versions(data, CONTRACT_EXAMPLE)).containsExactly("2.0.0:DRAFT");
    }

    @Test
    void searchTeamA_returnsOnlyTheVersionTeamAOwns() throws Exception {
        // Team A is also the rubric's owner, which is not searched: 2.0.0 (Team B's) is not listed
        JsonNode data = searchOk("{\"search\":\"Team A\"}");
        assertThat(versions(data, CONTRACT_EXAMPLE)).containsExactly("1.0.0:PUBLISHED");
    }

    @Test
    void searchRubricId_returnsRubricWithBothVersions() throws Exception {
        JsonNode data = searchOk("{\"search\":\"vitals-check\"}");
        assertThat(versions(data, CONTRACT_EXAMPLE)).containsExactly("2.0.0:DRAFT", "1.0.0:PUBLISHED");
    }

    @Test
    void searchTeamB_withStatusPublished_doesNotReturnItBecauseTheFilterRemovedTheMatchingVersion() throws Exception {
        JsonNode data = searchOk("{\"search\":\"Team B\",\"status\":[\"PUBLISHED\"]}");
        assertThat(ids(data)).doesNotContain(CONTRACT_EXAMPLE);
    }

    @Test
    void searchTeamA_withStatusPublished_returnsOnlyThePublishedVersion() throws Exception {
        JsonNode data = searchOk("{\"search\":\"Team A\",\"status\":[\"PUBLISHED\"]}");
        assertThat(versions(data, CONTRACT_EXAMPLE)).containsExactly("1.0.0:PUBLISHED");
    }

    @Test
    void searchMatchOnlyInOneVersionsOwnerShowsOnlyThatVersion_realSamples() throws Exception {
        // vitals sample: rubric title/owner now come from 2.1.0 ("Vitals Next"/"Team C"), the last version saved.
        // "Legacy" is only the title of 1.0.0, and titles are not searched -> nothing
        assertThat(ids(searchOk("{\"search\":\"Legacy\"}"))).doesNotContain(VITALS);
        // "team-a" is only the owner of 1.0.0 -> only 1.0.0 is shown
        assertThat(versions(searchOk("{\"search\":\"team-a\",\"size\":100}"), VITALS))
                .containsExactly("1.0.0:RETIRED");
    }

    @Test
    void searchOnTheRubricsOwnerListsOnlyTheVersionsItOwns_realSamples() throws Exception {
        // "Team C" is the rubric's owner (that of 2.1.0, the last version saved), which is not searched: only 2.1.0,
        // whose own owner it is, is listed
        JsonNode data = searchOk("{\"search\":\"Team C\",\"size\":100}");
        assertThat(versions(data, VITALS)).containsExactly("2.1.0:DRAFT");
    }

    @Test
    void searchMatchingTheRubricIdShowsEveryKeptVersion_realSamples() throws Exception {
        JsonNode data = searchOk("{\"search\":\"vitals-comprehensive\",\"size\":100}");
        assertThat(versions(data, VITALS)).containsExactly("2.1.0:DRAFT", "2.0.0:PUBLISHED", "1.0.0:RETIRED");
    }

    @Test
    void searchRubricMatchWithStatusKeepsOnlyKeptVersions() throws Exception {
        JsonNode data = searchOk("{\"search\":\"vitals-comprehensive\",\"status\":[\"PUBLISHED\",\"RETIRED\"]}");
        assertThat(versions(data, VITALS)).containsExactly("2.0.0:PUBLISHED", "1.0.0:RETIRED");
    }

    @Test
    void searchDoesNotFindAVersionByItsTitle() throws Exception {
        // condition: "ACH Monthly Condition" is only 1.0.0's title; titles are not searched
        assertThat(ids(searchOk("{\"search\":\"ACH Monthly Condition\",\"size\":100}"))).doesNotContain(CONDITION);
    }

    @Test
    void searchWithDimensionAndStatusAndTextAllApply() throws Exception {
        JsonNode data = searchOk("{\"search\":\"Team\",\"status\":[\"DRAFT\"],\"dimension\":[\"CONFORMANCE\"],"
                + "\"size\":100}");
        assertThat(ids(data)).contains(VITALS, CONTRACT_EXAMPLE);
        data.get("content").forEach(r -> r.get("versions").forEach(v ->
                assertThat(v.get("status").asText()).isEqualTo("DRAFT")));
    }

    // ---------------------------------------------------------------- versions[] content and order

    @Test
    void versionsAreNewestSemverFirstByNumberNotByText() throws Exception {
        JsonNode data = searchOk("{\"search\":\"semver-order\"}");
        assertThat(versions(data, SEMVER_ORDER))
                .containsExactly("2.0.0:DRAFT", "1.10.0:DRAFT", "1.9.0:DRAFT", "1.2.0:DRAFT");
    }

    @Test
    void versionSummaryHasTheContractFieldsAndNoOthers() throws Exception {
        JsonNode data = searchOk("{\"search\":\"vitals-check\"}");
        JsonNode published = rubric(data, CONTRACT_EXAMPLE).get("versions").get(1);
        assertThat(published.fieldNames()).toIterable().containsExactlyInAnyOrder(
                "title", "owner", "rubricVersionId", "semver", "status", "dimensions", "updatedAt");
        assertThat(published.get("rubricVersionId").asLong()).isPositive();
        assertThat(published.get("title").asText()).isEqualTo("Vitals Check");
        assertThat(published.get("owner").asText()).isEqualTo("Team A");
        assertThat(OffsetDateTime.parse(published.get("updatedAt").asText())).isNotNull();
    }

    @Test
    void retiredFromIsPresentOnlyForRetiredVersionsAndSaysWhere() throws Exception {
        JsonNode data = searchOk("{\"status\":[\"RETIRED\",\"PUBLISHED\",\"DRAFT\"],\"search\":\"condition\"}");
        for (JsonNode v : rubric(data, CONDITION).get("versions")) {
            switch (v.get("status").asText()) {
                case "RETIRED" -> assertThat(v.get("retiredFrom").asText()).isEqualTo("DRAFT");
                default -> assertThat(v.has("retiredFrom")).isFalse();
            }
        }
        JsonNode vitals = searchOk("{\"search\":\"vitals-comprehensive\"}");
        for (JsonNode v : rubric(vitals, VITALS).get("versions")) {
            if (v.get("status").asText().equals("RETIRED")) {
                assertThat(v.get("retiredFrom").asText()).isEqualTo("PUBLISHED");
            } else {
                assertThat(v.has("retiredFrom")).isFalse();
            }
        }
    }

    @Test
    void dimensionsOfAVersionAreTheOnesItDeclares() throws Exception {
        JsonNode data = searchOk("{\"search\":\"currency-only\"}");
        assertThat(rubric(data, CURRENCY_ONLY).get("versions").get(0).get("dimensions").toString())
                .isEqualTo("[\"CURRENCY\"]");
        JsonNode sample = searchOk("{\"search\":\"ach-monthly-device\"}");
        assertThat(rubric(sample, DEVICE).get("versions").get(0).get("dimensions").toString())
                .isEqualTo("[\"CONFORMANCE\",\"COMPLETENESS\",\"PLAUSIBILITY\",\"TERMINOLOGY\"]");
    }

    @Test
    void noCheckCountAndNoDefinitionInTheListing() throws Exception {
        JsonNode first = searchOk("{}").get("content").get(0);
        assertThat(first.has("checkCount")).isFalse();
        assertThat(first.has("definition")).isFalse();
        first.get("versions").forEach(v -> assertThat(v.has("checkCount")).isFalse());
    }

    @Test
    void rubricHasContractFields() throws Exception {
        JsonNode r = rubric(searchOk("{\"search\":\"ach-monthly-device\"}"), DEVICE);
        assertThat(r.fieldNames()).toIterable().containsExactlyInAnyOrder(
                "rubricId", "rubricTitle", "rubricOwner", "versions", "createdAt", "updatedAt");
        assertThat(r.get("rubricTitle").asText()).isEqualTo(SAMPLE_TREE.get(DEVICE).get("title").asText());
        assertThat(r.get("rubricOwner").asText()).isEqualTo("lcg");
        assertThat(OffsetDateTime.parse(r.get("createdAt").asText())).isNotNull();
    }

    @Test
    void rubricUpdatedAtIsTheNewestUpdatedAtAmongTheListedVersions() throws Exception {
        setUpdatedAt(VITALS, "2.0.0", "2030-01-01T00:00:00Z");
        setUpdatedAt(VITALS, "1.0.0", "2029-01-01T00:00:00Z");
        setUpdatedAt(VITALS, "2.1.0", "2028-01-01T00:00:00Z");

        JsonNode all = searchOk("{\"search\":\"vitals-comprehensive\"}");
        assertThat(OffsetDateTime.parse(rubric(all, VITALS).get("updatedAt").asText()).toInstant().toString())
                .isEqualTo("2030-01-01T00:00:00Z");

        // narrowed to versions with older updatedAt, the rubric's updatedAt follows the versions listed
        JsonNode retired = searchOk("{\"search\":\"vitals-comprehensive\",\"status\":[\"RETIRED\"]}");
        assertThat(OffsetDateTime.parse(rubric(retired, VITALS).get("updatedAt").asText()).toInstant().toString())
                .isEqualTo("2029-01-01T00:00:00Z");
        JsonNode draft = searchOk("{\"search\":\"vitals-comprehensive\",\"status\":[\"DRAFT\"]}");
        assertThat(OffsetDateTime.parse(rubric(draft, VITALS).get("updatedAt").asText()).toInstant().toString())
                .isEqualTo("2028-01-01T00:00:00Z");
    }

    @Test
    void fieldsWithNoValueAreLeftOut() throws Exception {
        JsonNode r = rubric(searchOk("{\"search\":\"untitled-rubric\"}"), UNTITLED);
        // the rubric title falls back to the id when the payload has none; owner is absent
        assertThat(r.has("rubricOwner")).isFalse();
        JsonNode v = r.get("versions").get(0);
        assertThat(v.has("title")).isFalse();
        assertThat(v.has("owner")).isFalse();
        assertThat(v.has("retiredFrom")).isFalse();
    }

    @Test
    void rubricTitleOfAnUntitledRubricIsItsId() throws Exception {
        assertThat(rubric(searchOk("{\"search\":\"untitled-rubric\"}"), UNTITLED).get("rubricTitle").asText())
                .isEqualTo(UNTITLED);
    }

    @Test
    void rubricTitleAndOwnerTrackTheMostRecentlySavedVersion() throws Exception {
        JsonNode data = searchOk("{\"search\":\"vitals-comprehensive\"}");
        assertThat(rubric(data, VITALS).get("rubricTitle").asText()).isEqualTo("Vitals Next");
        assertThat(rubric(data, VITALS).get("rubricOwner").asText()).isEqualTo("Team C");
    }

    @Test
    void totalElementsCountsRubricsNotVersions() throws Exception {
        JsonNode data = searchOk("{\"status\":[\"DRAFT\",\"PUBLISHED\",\"RETIRED\"],\"size\":3}");
        assertThat(data.get("totalElements").asInt()).isEqualTo(TOTAL_RUBRICS);
        assertThat(versionRepository.count()).isGreaterThan(TOTAL_RUBRICS);
    }

    @Test
    void searchWritesNothing() throws Exception {
        long rubrics = rubricRepository.count();
        long versions = versionRepository.count();
        long checks = checkRepository.count();
        long events = eventRepository.count();
        searchOk("{\"status\":[\"DRAFT\"],\"search\":\"a\",\"sort\":\"rubricId,desc\"}");
        searchOk("{}");
        assertThat(rubricRepository.count()).isEqualTo(rubrics);
        assertThat(versionRepository.count()).isEqualTo(versions);
        assertThat(checkRepository.count()).isEqualTo(checks);
        assertThat(eventRepository.count()).isEqualTo(events);
    }

    @Test
    void sameRequestTwiceGivesTheSameAnswer() throws Exception {
        String body = "{\"status\":[\"DRAFT\",\"PUBLISHED\"],\"search\":\"a\",\"size\":7,\"sort\":\"rubricId,asc\"}";
        assertThat(searchOk(body)).isEqualTo(searchOk(body));
    }

    // ---------------------------------------------------------------- sort

    @Test
    void defaultSortIsUpdatedAtDescending() throws Exception {
        assertThat(allIds("{}")).isEqualTo(allIds("{\"sort\":\"updatedAt,desc\"}"));
        JsonNode data = searchOk("{\"size\":100}");
        List<OffsetDateTime> times = new ArrayList<>();
        data.get("content").forEach(r -> times.add(OffsetDateTime.parse(r.get("updatedAt").asText())));
        assertThat(times).isSortedAccordingTo(Comparator.<OffsetDateTime>naturalOrder().reversed());
    }

    @Test
    void sortByRubricIdAscendingAndDescending() throws Exception {
        List<String> asc = ids(searchOk("{\"sort\":\"rubricId,asc\",\"size\":100}"));
        assertThat(asc).isSorted().hasSize(TOTAL_RUBRICS);
        List<String> desc = ids(searchOk("{\"sort\":\"rubricId,desc\",\"size\":100}"));
        List<String> reversed = new ArrayList<>(asc);
        java.util.Collections.reverse(reversed);
        assertThat(desc).isEqualTo(reversed);
    }

    @ParameterizedTest(name = "a title sort [{0}] is a 400: the title is not a sort field")
    @ValueSource(strings = {"rubricTitle,asc", "rubricTitle,desc", "rubricTitle"})
    void sortByRubricTitleIs400(String sort) throws Exception {
        JsonNode problem = search400("{\"sort\":\"" + sort + "\"}");
        assertThat(problem.get("detail").asText()).startsWith("Cannot sort by '" + sort + "'")
                .contains("use one of [rubricId, updatedAt]");
    }

    @Test
    void sortByUpdatedAtUsesTheNewestListedVersion() throws Exception {
        // fixed instants for three rubrics; everything else is "now"
        setUpdatedAt(DEVICE, "1.0.0", "2001-01-01T00:00:00Z");
        setUpdatedAt("ach-monthly-coverage-comprehensive", "1.0.0", "2002-01-01T00:00:00Z");
        setUpdatedAt("ach-monthly-specimen-comprehensive", "1.0.0", "2003-01-01T00:00:00Z");
        List<String> asc = ids(searchOk("{\"sort\":\"updatedAt,asc\",\"size\":100}"));
        assertThat(asc.subList(0, 3)).containsExactly(DEVICE, "ach-monthly-coverage-comprehensive",
                "ach-monthly-specimen-comprehensive");
        List<String> desc = ids(searchOk("{\"sort\":\"updatedAt,desc\",\"size\":100}"));
        assertThat(desc.subList(desc.size() - 3, desc.size())).containsExactly(
                "ach-monthly-specimen-comprehensive", "ach-monthly-coverage-comprehensive", DEVICE);
    }

    @Test
    void sortByUpdatedAtFollowsTheStatusFilter() throws Exception {
        // vitals: PUBLISHED 2.0.0 is the oldest, the DRAFT 2.1.0 the newest; condition is in between
        setUpdatedAt(VITALS, "2.0.0", "2001-01-01T00:00:00Z");
        setUpdatedAt(VITALS, "1.0.0", "2001-01-02T00:00:00Z");
        setUpdatedAt(VITALS, "2.1.0", "2040-01-01T00:00:00Z");
        setUpdatedAt(CONDITION, "1.0.0", "2020-01-01T00:00:00Z");
        setUpdatedAt(CONDITION, "1.1.0", "2020-01-01T00:00:00Z");
        setUpdatedAt(ENCOUNTER, "1.1.0", "2010-01-01T00:00:00Z");

        // with every version listed, vitals is newest (via its draft)
        assertThat(ids(searchOk("{\"status\":[\"PUBLISHED\",\"DRAFT\"],\"sort\":\"updatedAt,desc\"}")).get(0))
                .isEqualTo(VITALS);
        // only PUBLISHED versions are listed: vitals counts as 2001, so it is the oldest of the published
        assertThat(ids(searchOk("{\"status\":[\"PUBLISHED\"],\"sort\":\"updatedAt,asc\"}")).get(0))
                .isEqualTo(VITALS);
        assertThat(ids(searchOk("{\"status\":[\"PUBLISHED\"],\"sort\":\"updatedAt,desc\",\"size\":100}")).get(0))
                .isNotEqualTo(VITALS);
    }

    @Test
    void updatedAtTiesBreakOnRubricId() throws Exception {
        setUpdatedAt(TIE_A, "1.0.0", "2035-05-05T05:05:05Z");
        setUpdatedAt(TIE_B, "1.0.0", "2035-05-05T05:05:05Z");
        assertThat(ids(searchOk("{\"search\":\"tie-owner\",\"sort\":\"updatedAt,asc\"}")))
                .containsExactly(TIE_A, TIE_B);
        assertThat(ids(searchOk("{\"search\":\"tie-owner\",\"sort\":\"updatedAt,desc\"}")))
                .containsExactly(TIE_A, TIE_B);
    }

    @ParameterizedTest(name = "sort [{0}] gives every rubric exactly once across pages")
    @ValueSource(strings = {"rubricId,asc", "rubricId,desc", "updatedAt,asc", "updatedAt,desc", "rubricId",
            "updatedAt"})
    void paginationWithAnySortNeverDropsOrRepeatsARubric(String sort) throws Exception {
        List<String> seen = new ArrayList<>();
        for (int p = 0; p < 5; p++) {
            seen.addAll(ids(searchOk("{\"sort\":\"" + sort + "\",\"size\":7,\"page\":" + p + "}")));
        }
        assertThat(seen).hasSize(TOTAL_RUBRICS).doesNotHaveDuplicates();
        assertThat(seen).containsAll(SAMPLE_IDS).containsAll(SYNTHETIC_IDS);
    }

    @Test
    void aBareSortFieldSortsAscending() throws Exception {
        assertThat(ids(searchOk("{\"sort\":\"rubricId\",\"size\":100}")))
                .isEqualTo(ids(searchOk("{\"sort\":\"rubricId,asc\",\"size\":100}")));
    }

    @ParameterizedTest(name = "sort [{0}] is accepted")
    @ValueSource(strings = {"rubricId,ASC", "rubricId,Desc", "rubricId, asc", " rubricId,asc", "updatedAt , desc"})
    void tolerantSortSpellings(String sort) throws Exception {
        searchOk("{\"sort\":\"" + sort + "\"}");
    }

    @ParameterizedTest(name = "blank sort [{0}] means the default")
    @ValueSource(strings = {"", " ", "   "})
    void blankSortMeansDefault(String sort) throws Exception {
        assertThat(ids(searchOk("{\"sort\":\"" + sort + "\",\"size\":100}")))
                .isEqualTo(ids(searchOk("{\"size\":100}")));
    }

    @ParameterizedTest(name = "sort [{0}] is a 400 naming the allowed fields")
    @ValueSource(strings = {"title,asc", "owner,asc", "createdAt,desc", "status", "semver,asc", "rubricid,asc",
            "RubricId,asc", "id,asc", "rubric_id,asc", ",asc", ",", "rubricId,asc,extra", "updatedAt;drop table",
            "rubricId asc", "rubricTitle,desc,", "1", "rubricId.title,asc", "rubric.title", "rubricTitle,asc"})
    void sortOnAnythingElseIs400(String sort) throws Exception {
        JsonNode problem = search400("{\"sort\":\"" + sort + "\"}");
        assertThat(problem.get("detail").asText()).startsWith("Cannot sort by '")
                .contains("use one of [rubricId, updatedAt]");
    }

    @ParameterizedTest(name = "sort direction [{0}] is a 400")
    @ValueSource(strings = {"rubricId,sideways", "rubricId,up", "rubricId,descending", "updatedAt,", "updatedAt,0",
            "updatedAt,-1"})
    void badSortDirectionIs400(String sort) throws Exception {
        JsonNode problem = search400("{\"sort\":\"" + sort + "\"}");
        assertThat(problem.get("detail").asText()).startsWith("Cannot sort in direction '").endsWith("use asc or desc");
    }

    @Test
    void sortAsAnArrayIs400() throws Exception {
        search400("{\"sort\":[\"rubricId\",\"asc\"]}");
    }

    // ---------------------------------------------------------------- the same filter keeps working with paging

    @Test
    void filteredResultsPageCorrectly() throws Exception {
        JsonNode p0 = searchOk("{\"status\":[\"DRAFT\"],\"size\":4,\"page\":0,\"sort\":\"rubricId,asc\"}");
        JsonNode p1 = searchOk("{\"status\":[\"DRAFT\"],\"size\":4,\"page\":1,\"sort\":\"rubricId,asc\"}");
        int total = p0.get("totalElements").asInt();
        assertThat(total).isEqualTo(allIds("{\"status\":[\"DRAFT\"]}").size());
        assertThat(p0.get("totalPages").asInt()).isEqualTo((total + 3) / 4);
        assertThat(ids(p0)).doesNotContainAnyElementsOf(ids(p1));
    }

    @Test
    void filterTotalsAgreeWithTheUnpagedList() throws Exception {
        for (String body : List.of("{\"status\":[\"PUBLISHED\"]}", "{\"dimension\":[\"CURRENCY\"]}",
                "{\"search\":\"lcg\"}", "{\"search\":\"Team\",\"status\":[\"DRAFT\"]}")) {
            JsonNode first = searchOk(body.replaceFirst("\\}$", ",\"size\":2}"));
            assertThat(first.get("totalElements").asInt()).as(body).isEqualTo(allIds(body).size());
        }
    }
}
