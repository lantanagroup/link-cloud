package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.JsonNode;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.context.annotation.Import;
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
 * and every 400.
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
            List<String> stored = versionRepository.findByRubricId(id).stream().map(v -> v.getSemver()).toList();
            assertThat(versionsOf(data, id)).as(id).containsExactlyInAnyOrderElementsOf(stored);
        }
    }

    @Test
    void eachEntryHasTheRubricIdAndItsVersionsOnly() throws Exception {
        JsonNode entry = findIds(TIE_A).get(0);
        assertThat(entry.fieldNames()).toIterable().containsExactly("rubricId", "versions");
        assertThat(entry.get("versions").get(0).isTextual()).isTrue();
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

    // ---------------------------------------------------------------- helpers

    private MvcResult call(MockHttpServletRequestBuilder request) throws Exception {
        return mvc.perform(request).andReturn();
    }

    private JsonNode findIds(String text) throws Exception {
        MvcResult r = call(get(PATH).param("search", text));
        assertThat(r.getResponse().getStatus()).as(r.getResponse().getContentAsString()).isEqualTo(200);
        return JSON.readTree(r.getResponse().getContentAsString(StandardCharsets.UTF_8)).get("data");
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
                entry.get("versions").forEach(v -> out.add(v.asText()));
                return out;
            }
        }
        throw new AssertionError(rubricId + " is not in " + foundIds(data));
    }
}
