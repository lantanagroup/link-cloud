package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.JsonNode;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.context.annotation.Import;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.request.MockHttpServletRequestBuilder;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;

/**
 * {@code GET /rubrics/$search-rubric-ids}, checked on the sample rubrics: what is found (rubric id only, case
 * ignored, typed text never a pattern), every version in every status newest first, the order of the ids, trimming,
 * paging (by rubric id, with the rules of the rubric list) and every 400.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:rubricsampledata;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(RubricSampleDataTestBase.Config.class)
class RubricSearchRubricIdsSampleDataTest extends RubricSampleDataTestBase {

    private static final String PATH = BASE + "/$search-rubric-ids";
    private static final String TOO_SHORT = "at least 3 characters required";
    private static final String TOO_LONG = "at most 128 characters only";

    // ---------------------------------------------------------------- what is found

    @ParameterizedTest(name = "[{0}] finds every rubric id containing it, and only those, in order")
    @ValueSource(strings = {"ach", "monthly", "rubric", "comprehensive", "tie", "-or", "vit", "e-a"})
    void findsEveryIdContainingTheText(String text) throws Exception {
        List<String> expected = idsContaining(text);

        assertThat(expected).isNotEmpty();
        assertThat(foundIds(findIds(text))).containsExactlyElementsOf(expected);
    }

    @ParameterizedTest(name = "[{0}] is matched without regard to case")
    @ValueSource(strings = {"TIE", "Tie", "tIe"})
    void caseIsIgnored(String text) throws Exception {
        assertThat(foundIds(findIds(text))).contains(TIE_A, TIE_B)
                .containsExactlyElementsOf(idsContaining("tie"));
    }

    @Test
    void aWholeIdFindsThatRubric() throws Exception {
        assertThat(foundIds(findIds(SEMVER_ORDER))).containsExactly(SEMVER_ORDER);
    }

    // titles and owners are not searched: these are only in titles ("Vitals Legacy", "Same Title") or owners
    @ParameterizedTest(name = "[{0}], found only in a title or an owner, finds nothing")
    @ValueSource(strings = {"legacy", "same title", "team", "brien", "order-owner"})
    void onlyTheIdIsSearched(String text) throws Exception {
        assertThat(findIds(text)).isEmpty();
    }

    @Test
    void nothingFoundIsAnEmptyList() throws Exception {
        JsonNode data = findIds("no-such-rubric");
        assertThat(data.isArray()).isTrue();
        assertThat(data).isEmpty();
    }

    // % and _ are text to find, not LIKE wildcards: "ach_monthly" would match "ach-monthly-..." as a pattern
    @ParameterizedTest(name = "[{0}] is matched as typed, not as a pattern")
    @ValueSource(strings = {"ach_monthly", "%%%", "a%c", "___", "[a-z]", "\\\\\\"})
    void wildcardsMatchThemselves(String text) throws Exception {
        assertThat(findIds(text)).isEmpty();
    }

    // ---------------------------------------------------------------- versions

    @Test
    void everyVersionInEveryStatusIsListedNewestFirst() throws Exception {
        // vitals: 2.1.0 DRAFT, 2.0.0 PUBLISHED, 1.0.0 RETIRED; condition: 1.1.0 RETIRED from DRAFT, 1.0.0 PUBLISHED
        assertThat(versionsOf(findIds(VITALS), VITALS)).containsExactly("2.1.0", "2.0.0", "1.0.0");
        assertThat(versionsOf(findIds(CONDITION), CONDITION)).containsExactly("1.1.0", "1.0.0");
    }

    @Test
    void versionsAreOrderedByNumberNotByText() throws Exception {
        // saved as 1.9.0, 2.0.0, 1.2.0, 1.10.0; as text 1.9.0 would come before 1.10.0
        assertThat(versionsOf(findIds(SEMVER_ORDER), SEMVER_ORDER))
                .containsExactly("2.0.0", "1.10.0", "1.9.0", "1.2.0");
    }

    @Test
    void eachRubricHasExactlyItsOwnVersions() throws Exception {
        JsonNode data = findIds("ach");
        for (JsonNode rubric : data) {
            String id = rubric.get("rubricId").asText();
            List<String> stored = versionRepository.findByRubricIdAndDeletedFalse(id).stream().map(v -> v.getSemver()).toList();
            assertThat(versionsOf(data, id)).as(id).containsExactlyInAnyOrderElementsOf(stored);
        }
    }

    @Test
    void eachEntryHasTheRubricIdAndItsVersionsOnly() throws Exception {
        JsonNode entry = findIds(TIE_A).get(0);
        assertThat(entry.fieldNames()).toIterable().containsExactly("rubricId", "versions");
        assertThat(entry.get("versions").get(0).fieldNames()).toIterable().containsExactly("semver", "description");
    }

    @Test
    void eachVersionCarriesItsOwnDescriptionAndOneWithoutLeavesItOut() throws Exception {
        for (JsonNode version : findIds(VITALS).get(0).get("versions")) {
            String semver = version.get("semver").asText();
            assertThat(version.get("description").asText()).as(semver)
                    .isEqualTo(getVersionOk(VITALS, semver).get("description").asText());
        }
        assertThat(findIds(UNTITLED).get(0).get("versions").get(0).has("description")).isFalse();
    }

    @Test
    void theEnvelopeCarriesTheMessage() throws Exception {
        MvcResult r = call(get(PATH).param("search", "tie"));
        JsonNode envelope = JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
        assertThat(envelope.get("message").asText()).isEqualTo("Rubric ids fetched successfully");
    }

    // ---------------------------------------------------------------- length and trimming

    @ParameterizedTest(name = "[{0}] is trimmed before it is searched")
    @ValueSource(strings = {"  tie", "tie  ", "  tie  ", "\ttie\n"})
    void spacesAroundTheTextAreTrimmed(String text) throws Exception {
        assertThat(foundIds(findIds(text))).contains(TIE_A, TIE_B)
                .containsExactlyElementsOf(idsContaining("tie"));
    }

    @Test
    void exactlyThreeCharactersIsAccepted() throws Exception {
        assertThat(foundIds(findIds("e-a"))).contains(TIE_A).containsExactlyElementsOf(idsContaining("e-a"));
    }

    @Test
    void exactly128CharactersIsAccepted() throws Exception {
        assertThat(findIds("a".repeat(128))).isEmpty();
    }

    @ParameterizedTest(name = "[{0}] is too short")
    @ValueSource(strings = {"", " ", "a", "ti", "   ", " ti ", "\t\n"})
    void fewerThanThreeCharactersOnceTrimmedIsA400(String text) throws Exception {
        assertThat(refused(get(PATH).param("search", text)).get("detail").asText()).isEqualTo(TOO_SHORT);
    }

    @Test
    void noSearchParameterIsA400() throws Exception {
        assertThat(refused(get(PATH)).get("detail").asText()).isEqualTo(TOO_SHORT);
    }

    @Test
    void moreThan128CharactersOnceTrimmedIsA400() throws Exception {
        assertThat(refused(get(PATH).param("search", "a".repeat(129))).get("detail").asText())
                .isEqualTo(TOO_LONG);
    }

    @Test
    void spacesDoNotCountTowardsTheLimit() throws Exception {
        assertThat(findIds("  " + "a".repeat(128) + "  ")).isEmpty();
    }

    @Test
    void lowercasingDoesNotDependOnTheDefaultLocale() throws Exception {
        // under a Turkish locale "I" lowercases to a dotless "ı", which no id has; the search uses Locale.ROOT
        Locale before = Locale.getDefault();
        try {
            Locale.setDefault(Locale.forLanguageTag("tr"));
            assertThat(foundIds(findIds("TIE"))).contains(TIE_A, TIE_B)
                    .containsExactlyElementsOf(idsContaining("tie"));
        } finally {
            Locale.setDefault(before);
        }
    }

    // ---------------------------------------------------------------- paging

    @Test
    void withoutPageOrSizeTheFirstPageOfTwentyIsReturned() throws Exception {
        List<String> all = seedPagingRubrics();

        JsonNode data = pageOf(PAGING, null, null);
        assertThat(data.get("page").asInt()).isZero();
        assertThat(data.get("size").asInt()).isEqualTo(20);
        assertThat(data.get("totalElements").asInt()).isEqualTo(all.size());
        assertThat(data.get("totalPages").asInt()).isEqualTo((all.size() + 19) / 20);
        assertThat(foundIds(data.get("content"))).containsExactlyElementsOf(all.subList(0, 20));
    }

    @Test
    void thePageShapeIsTheRubricListOne() throws Exception {
        assertThat(pageOf("tie", null, null).fieldNames()).toIterable()
                .containsExactly("content", "page", "size", "totalElements", "totalPages");
    }

    @ParameterizedTest(name = "pages of {0} together give every match once, in order")
    @ValueSource(ints = {1, 2, 3, 5, 7, 20})
    void walkingThePagesGivesEveryMatchOnceInOrder(int size) throws Exception {
        List<String> all = seedPagingRubrics();
        JsonNode first = pageOf(PAGING, 0, size);
        int totalPages = first.get("totalPages").asInt();
        assertThat(totalPages).isEqualTo((all.size() + size - 1) / size);

        List<String> walked = new ArrayList<>();
        for (int page = 0; page < totalPages; page++) {
            JsonNode data = pageOf(PAGING, page, size);
            assertThat(data.get("page").asInt()).isEqualTo(page);
            assertThat(data.get("totalElements").asInt()).isEqualTo(all.size());
            assertThat(data.get("content").size()).isLessThanOrEqualTo(size);
            walked.addAll(foundIds(data.get("content")));
        }
        assertThat(walked).containsExactlyElementsOf(all);
    }

    @Test
    void aRubricsVersionsAreNeverSplitAcrossPages() throws Exception {
        // one rubric a page: each still carries every version it has
        List<String> all = idsContaining("vit");
        for (int page = 0; page < all.size(); page++) {
            JsonNode content = pageOf("vit", page, 1).get("content");
            assertThat(content).hasSize(1);
            String id = content.get(0).get("rubricId").asText();
            List<String> stored = versionRepository.findByRubricIdAndDeletedFalse(id).stream().map(v -> v.getSemver()).toList();
            assertThat(versionsOf(content, id)).as(id).containsExactlyInAnyOrderElementsOf(stored);
        }
        assertThat(versionsOf(pageOf(VITALS, 0, 1).get("content"), VITALS))
                .containsExactly("2.1.0", "2.0.0", "1.0.0");
    }

    @Test
    void aPagePastTheLastIsEmptyButKeepsTheTotals() throws Exception {
        int total = idsContaining("tie").size();
        JsonNode data = pageOf("tie", 50, 20);
        assertThat(data.get("content")).isEmpty();
        assertThat(data.get("page").asInt()).isEqualTo(50);
        assertThat(data.get("totalElements").asInt()).isEqualTo(total);
        assertThat(data.get("totalPages").asInt()).isEqualTo(1);
    }

    @Test
    void nothingFoundIsAnEmptyPage() throws Exception {
        JsonNode data = pageOf("no-such-rubric", null, null);
        assertThat(data.get("content")).isEmpty();
        assertThat(data.get("totalElements").asInt()).isZero();
        assertThat(data.get("totalPages").asInt()).isZero();
    }

    @ParameterizedTest(name = "size {0} is capped at 100")
    @ValueSource(ints = {101, 500, Integer.MAX_VALUE})
    void aSizeAboveOneHundredIsCapped(int size) throws Exception {
        List<String> all = seedPagingRubrics();
        JsonNode data = pageOf(PAGING, 0, size);
        assertThat(data.get("size").asInt()).isEqualTo(100);
        assertThat(foundIds(data.get("content"))).containsExactlyElementsOf(all);
    }

    @Test
    void theLargestPageIsAccepted() throws Exception {
        assertThat(pageOf("tie", 10_000, 1).get("content")).isEmpty();
    }

    @ParameterizedTest(name = "page {0} is a 400 that names page")
    @ValueSource(ints = {-1, -100, 10_001, Integer.MIN_VALUE})
    void aPageOutOfRangeIsA400(int page) throws Exception {
        JsonNode problem = refused(get(PATH).param("search", "tie").param("page", String.valueOf(page)));
        assertThat(problem.get("detail").asText()).isEqualTo(INVALID_SEARCH);
        assertThat(problem.get("errors")).hasSize(1);
        assertThat(problem.get("errors").get(0).asText()).startsWith("page: ");
    }

    @ParameterizedTest(name = "size {0} is a 400 that names size")
    @ValueSource(ints = {0, -1, Integer.MIN_VALUE})
    void aSizeBelowOneIsA400(int size) throws Exception {
        JsonNode problem = refused(get(PATH).param("search", "tie").param("size", String.valueOf(size)));
        assertThat(problem.get("detail").asText()).isEqualTo(INVALID_SEARCH);
        assertThat(problem.get("errors")).hasSize(1);
        assertThat(problem.get("errors").get(0).asText()).startsWith("size: ");
    }

    @Test
    void aBadPageAndABadSizeAreBothListed() throws Exception {
        JsonNode problem = refused(get(PATH).param("search", "tie").param("page", "-1").param("size", "0"));
        assertThat(problem.get("errors")).hasSize(2);
    }

    @ParameterizedTest(name = "{0}=abc is a 400 that names it")
    @ValueSource(strings = {"page", "size"})
    void aPageOrSizeThatIsNotANumberIsA400(String name) throws Exception {
        assertThat(refused(get(PATH).param("search", "tie").param(name, "abc")).get("detail").asText())
                .isEqualTo("Invalid value for parameter '" + name + "'");
    }

    @Test
    void theSearchTextIsStillCheckedWhenPagingIsGiven() throws Exception {
        assertThat(refused(get(PATH).param("search", "ti").param("page", "0").param("size", "5"))
                .get("detail").asText()).isEqualTo(TOO_SHORT);
    }

    // ---------------------------------------------------------------- helpers

    private static final String INVALID_SEARCH = "Invalid rubric search request";
    private static final String PAGING = "paging";
    private static final int PAGING_RUBRICS = 25;

    // more rubrics than one default page holds, all found by PAGING and nothing else; their ids, in order
    private List<String> seedPagingRubrics() throws Exception {
        List<String> ids = new ArrayList<>();
        for (int i = 1; i <= PAGING_RUBRICS; i++) {
            String id = String.format("paging-%02d", i);
            save(id, json(synthetic(id, "1.0.0", "Paging " + i, "o", "CONFORMANCE")), MediaType.APPLICATION_JSON,
                    "loader");
            ids.add(id);
        }
        assertThat(idsContaining(PAGING)).as("no sample rubric is found by " + PAGING).isEmpty();
        return ids;
    }

    // one page of what the text finds; a null page or size is left out of the request
    private JsonNode pageOf(String text, Integer page, Integer size) throws Exception {
        MockHttpServletRequestBuilder request = get(PATH).param("search", text);
        if (page != null) {
            request.param("page", String.valueOf(page));
        }
        if (size != null) {
            request.param("size", String.valueOf(size));
        }
        MvcResult r = call(request);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8)).get("data");
    }

    private MvcResult call(MockHttpServletRequestBuilder request) throws Exception {
        return mvc.perform(request).andReturn();
    }

    // every rubric the text finds: the first page at the largest size, which holds every seeded rubric
    private JsonNode findIds(String text) throws Exception {
        JsonNode data = pageOf(text, 0, 100);
        assertThat(data.get("totalPages").asInt()).isLessThanOrEqualTo(1);
        return data.get("content");
    }

    private JsonNode refused(MockHttpServletRequestBuilder request) throws Exception {
        MvcResult r = call(request);
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(400);
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8));
    }

    // every seeded rubric id containing the text, in order
    private static List<String> idsContaining(String text) {
        return Stream.concat(SAMPLE_IDS.stream(), SYNTHETIC_IDS.stream()).filter(id -> id.contains(text)).sorted()
                .toList();
    }

    private static List<String> foundIds(JsonNode data) {
        List<String> out = new ArrayList<>();
        data.forEach(entry -> out.add(entry.get("rubricId").asText()));
        return out;
    }

    private static List<String> versionsOf(JsonNode data, String rubricId) {
        for (JsonNode entry : data) {
            if (entry.get("rubricId").asText().equals(rubricId)) {
                List<String> out = new ArrayList<>();
                entry.get("versions").forEach(v -> out.add(v.get("semver").asText()));
                return out;
            }
        }
        throw new AssertionError(rubricId + " is not in " + foundIds(data));
    }
}
