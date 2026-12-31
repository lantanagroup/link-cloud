package com.lantanagroup.link.validation.controllers;

import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.dataformat.yaml.YAMLMapper;
import com.lantanagroup.link.shared.http.ApiProblems;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.enums.CheckTestOutcome;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto;
import com.lantanagroup.link.validation.models.ScoreCardDto;
import com.lantanagroup.link.validation.models.SummaryDto;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.RubricLifecycleException;
import com.lantanagroup.link.validation.exceptions.RubricPreconditionFailedException;
import com.lantanagroup.link.validation.exceptions.RubricSampleTooLargeException;
import com.lantanagroup.link.validation.exceptions.RubricSampleUnavailableException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import com.lantanagroup.link.validation.models.RubricIdSemverCheckDto;
import com.lantanagroup.link.validation.models.RubricSearchRequest;
import com.lantanagroup.link.validation.models.RubricSettingsDto;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.records.RubricSavePrecondition;
import com.lantanagroup.link.validation.records.RubricSearch;
import com.lantanagroup.link.validation.records.RubricSearchResult;
import com.lantanagroup.link.validation.services.RubricLifecycleService;
import com.lantanagroup.link.validation.services.RubricQueryService;
import com.lantanagroup.link.validation.services.RubricRegistryService;
import com.lantanagroup.link.validation.services.RubricRegistryService.DefinitionPreview;
import com.lantanagroup.link.validation.services.CheckTestInputReader;
import com.lantanagroup.link.validation.services.RubricCheckTestService;
import com.lantanagroup.link.validation.services.RubricSampleService;
import com.lantanagroup.link.validation.services.RubricSettingsService;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Nested;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.context.annotation.Import;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.PageImpl;
import org.springframework.data.domain.Pageable;
import org.springframework.data.domain.Sort;
import org.springframework.http.HttpHeaders;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.MvcResult;

import java.nio.charset.StandardCharsets;
import java.time.OffsetDateTime;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.stream.Collectors;
import java.util.stream.IntStream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.hasSize;
import static org.hamcrest.Matchers.startsWith;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.ArgumentMatchers.isNull;
import static org.mockito.Mockito.doThrow;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.delete;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.put;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.header;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * The endpoints the rubric management interface needs beyond register, publish and retire: searching the
 * list, checking a definition without saving it, exporting one, the settings, saves that refuse to replace
 * unseen work, and deleting a draft. {@link RubricControllerTest} covers the rest of the controller.
 */
@WebMvcTest(RubricController.class)
@AutoConfigureMockMvc(addFilters = false)
@Import(RubricRequestReader.class)
class RubricControllerManagementTest {

    private static final String BASE = "/api/validation/rubrics";
    private static final MediaType YAML = MediaType.parseMediaType("application/yaml");

    @Autowired
    private MockMvc mockMvc;

    @MockBean
    private RubricRegistryService registry;

    @MockBean
    private RubricLifecycleService lifecycle;

    @MockBean
    private RubricQueryService queries;

    @MockBean
    private RubricSettingsService settings;

    @MockBean
    private RubricSampleService samples;

    @MockBean
    private RubricCheckTestService checkTests;

    private static String validJson(String id, String semver) {
        return """
                {
                  "id": "%s",
                  "semver": "%s",
                  "description": "Demo Rubric",
                  "owner": "qa",
                  "dimensions": ["CONFORMANCE"],
                  "scoringPolicy": { "type": "piqi-dimension-status", "rollup": "worst-of" },
                  "checks": [
                    {
                      "id": "c1",
                      "type": "FHIRPATH",
                      "dimension": "CONFORMANCE",
                      "severityOverride": "ERROR",
                      "parameters": { "expression": "Patient.name.exists()", "code": "001" },
                      "ordinal": 0,
                      "enabled": true
                    }
                  ]
                }
                """.formatted(id, semver);
    }

    private static final String VALID_YAML = """
            id: piqi.core
            semver: 1.0.0
            description: Demo Rubric
            dimensions:
              - CONFORMANCE
            scoringPolicy:
              type: piqi-pass-fail
            checks:
              - id: c1
                type: FHIRPATH
                dimension: CONFORMANCE
                severityOverride: ERROR
                parameters:
                  expression: Patient.name.exists()
            """;

    private static RubricRegistryService.RegisteredVersion created(RubricVersion version) {
        return new RubricRegistryService.RegisteredVersion(version, rubric(version.getRubricId()), true);
    }

    private static RubricVersion version(long id, String rubricId, String semver, RubricVersionStatus status) {
        return RubricVersion.builder()
                .rubricVersionId(id)
                .rubricId(rubricId)
                .semver(semver)
                .status(status)
                .checksum("abc123")
                .createdBy("qa")
                .createdAt(OffsetDateTime.now())
                .build();
    }

    private static Rubric rubric(String rubricId) {
        return Rubric.builder().rubricId(rubricId).title("Demo Rubric").owner("qa")
                .createdAt(OffsetDateTime.now()).updatedAt(OffsetDateTime.now()).build();
    }

    private Page<Rubric> onePage() {
        return new PageImpl<>(List.of(rubric("piqi.core")), Pageable.ofSize(20), 1);
    }

    private RubricSearchResult found() {
        return new RubricSearchResult(onePage(), Map.of(), statusCounts(0, 0, 0));
    }

    private static Map<RubricVersionStatus, Long> statusCounts(long draft, long published, long retired) {
        Map<RubricVersionStatus, Long> counts = new EnumMap<>(RubricVersionStatus.class);
        counts.put(RubricVersionStatus.DRAFT, draft);
        counts.put(RubricVersionStatus.PUBLISHED, published);
        counts.put(RubricVersionStatus.RETIRED, retired);
        return counts;
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("GET /  (search, filter, sort)")
    class ListRubrics {

        @Test
        @DisplayName("search and owner are passed to the registry, trimmed")
        void passesSearchAndOwner() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());

            mockMvc.perform(get(BASE).param("search", "  core ").param("owner", "qa").param("status", "DRAFT"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.content[0].rubricId").value("piqi.core"));

            verify(queries).searchRubrics(eq(new RubricSearch(RubricVersionStatus.DRAFT, "core", "qa")), any());
        }

        @Test
        @DisplayName("a blank search or owner is no filter")
        void blankIsNoFilter() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());

            mockMvc.perform(get(BASE).param("search", " ").param("owner", "")).andExpect(status().isOk());

            verify(queries).searchRubrics(eq(RubricSearch.ANY), any());
        }

        @Test
        @DisplayName("sorts by rubric id by default, and always ends the sort on the id")
        void sortEndsOnId() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            ArgumentCaptor<Pageable> pageable = ArgumentCaptor.forClass(Pageable.class);

            mockMvc.perform(get(BASE).param("sort", "updatedAt,desc").param("page", "2").param("size", "5"))
                    .andExpect(status().isOk());

            verify(queries).searchRubrics(any(), pageable.capture());
            assertEquals(2, pageable.getValue().getPageNumber());
            assertEquals(5, pageable.getValue().getPageSize());
            assertEquals(Sort.by(Sort.Order.desc("updatedAt"), Sort.Order.asc("rubricId")), pageable.getValue().getSort());
        }

        @Test
        @DisplayName("a page size over 100 is served as 100, the cap $search applies")
        void pageSizeIsCapped() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            ArgumentCaptor<Pageable> pageable = ArgumentCaptor.forClass(Pageable.class);

            mockMvc.perform(get(BASE).param("size", "1000")).andExpect(status().isOk());
            mockMvc.perform(get(BASE).param("size", "100")).andExpect(status().isOk());

            verify(queries, org.mockito.Mockito.times(2)).searchRubrics(any(), pageable.capture());
            assertEquals(100, pageable.getAllValues().get(0).getPageSize());
            assertEquals(100, pageable.getAllValues().get(1).getPageSize());
        }

        @Test
        @DisplayName("a sort that already names the id is left as it is: SQL Server refuses a column twice in ORDER BY")
        void sortOnIdIsNotRepeated() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            ArgumentCaptor<Pageable> pageable = ArgumentCaptor.forClass(Pageable.class);

            mockMvc.perform(get(BASE)).andExpect(status().isOk()); // the default sort
            mockMvc.perform(get(BASE).param("sort", "rubricId,desc")).andExpect(status().isOk());
            mockMvc.perform(get(BASE).param("sort", "owner,asc").param("sort", "rubricId,desc")).andExpect(status().isOk());

            verify(queries, org.mockito.Mockito.times(3)).searchRubrics(any(), pageable.capture());
            assertEquals(Sort.by(Sort.Order.asc("rubricId")), pageable.getAllValues().get(0).getSort());
            assertEquals(Sort.by(Sort.Order.desc("rubricId")), pageable.getAllValues().get(1).getSort());
            assertEquals(Sort.by(Sort.Order.asc("owner"), Sort.Order.desc("rubricId")), pageable.getAllValues().get(2).getSort());
        }

        @Test
        @DisplayName("sort by description reaches the query as the title property; title itself is not offered")
        void sortsByDescription() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            ArgumentCaptor<Pageable> pageable = ArgumentCaptor.forClass(Pageable.class);

            mockMvc.perform(get(BASE).param("sort", "description,desc")).andExpect(status().isOk());
            mockMvc.perform(get(BASE).param("sort", "title,desc")).andExpect(status().isBadRequest());

            verify(queries).searchRubrics(any(), pageable.capture());
            assertEquals(Sort.by(Sort.Order.desc("title"), Sort.Order.asc("rubricId")), pageable.getValue().getSort());
        }

        @Test
        @DisplayName("a sort on a property the list does not offer -> 400, and no query is run")
        void refusesUnknownSort() throws Exception {
            mockMvc.perform(get(BASE).param("sort", "checksum,asc"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value(containsString("Cannot sort by 'checksum'")));

            verify(queries, never()).searchRubrics(any(), any());
        }

        @Test
        @DisplayName("search text longer than $search accepts -> 400, and no query is run; at the limit it is accepted")
        void refusesOverlongSearch() throws Exception {
            mockMvc.perform(get(BASE).param("search", "x".repeat(RubricSearchRequest.MAX_SEARCH_LENGTH + 1)))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("search: size must be between 0 and "
                            + RubricSearchRequest.MAX_SEARCH_LENGTH));
            verify(queries, never()).searchRubrics(any(), any());

            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            when(queries.versionsByRubricId(any(), any())).thenReturn(Map.of());
            mockMvc.perform(get(BASE).param("search", "x".repeat(RubricSearchRequest.MAX_SEARCH_LENGTH)))
                    .andExpect(status().isOk());
        }

        @Test
        @DisplayName("with a status the versions are trimmed to it")
        void statusTrimsVersions() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            when(queries.versionsByRubricId(any(), any())).thenReturn(Map.of());

            mockMvc.perform(get(BASE).param("status", "DRAFT")).andExpect(status().isOk());

            verify(queries).versionsByRubricId(any(), eq(RubricVersionStatus.DRAFT));
        }

        @Test
        @DisplayName("allVersions=true keeps every version of the rubrics the status matched")
        void allVersionsKeepsEveryVersion() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            when(queries.versionsByRubricId(any(), any())).thenReturn(Map.of());

            mockMvc.perform(get(BASE).param("status", "DRAFT").param("allVersions", "true")).andExpect(status().isOk());

            verify(queries).searchRubrics(eq(new RubricSearch(RubricVersionStatus.DRAFT, null, null)), any());
            verify(queries).versionsByRubricId(any(), isNull());
        }

        @Test
        @DisplayName("each version carries its check count; a version with no counted checks has 0")
        void versionsCarryCheckCounts() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(onePage());
            when(queries.versionsByRubricId(any(), any())).thenReturn(Map.of("piqi.core", List.of(
                    version(7L, "piqi.core", "2.0.0", RubricVersionStatus.DRAFT),
                    version(8L, "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED))));
            when(queries.checkCounts(List.of(7L, 8L))).thenReturn(Map.of(7L, 97));

            mockMvc.perform(get(BASE))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.content[0].versions[0].checkCount").value(97))
                    .andExpect(jsonPath("$.data.content[0].versions[1].checkCount").value(0));
        }

        @Test
        @DisplayName("nothing matching -> 200 with an empty page")
        void emptyIsStillOk() throws Exception {
            when(queries.searchRubrics(any(), any())).thenReturn(Page.empty(Pageable.ofSize(20)));

            mockMvc.perform(get(BASE).param("search", "nothing"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.content", hasSize(0)))
                    .andExpect(jsonPath("$.data.totalElements").value(0));
        }
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("POST /$search")
    class SearchRubrics {

        private static final String SEARCH = BASE + "/$search";

        private org.springframework.test.web.servlet.ResultActions search(String body) throws Exception {
            var request = post(SEARCH).contentType(MediaType.APPLICATION_JSON);
            return mockMvc.perform(body == null ? request : request.content(body));
        }

        // Which rubrics come back, in what order and with which versions is the registry's job, and is tested in
        // RubricQueryServiceSearchTest. These tests cover what the controller does: read the body, hand the
        // request to the registry, shape the response, and turn a refusal into a 400.

        @Test
        @DisplayName("the page carries statusCounts: one number per status, by name, next to the paging fields")
        void carriesTheStatusCounts() throws Exception {
            when(queries.search(any())).thenReturn(
                    new RubricSearchResult(onePage(), Map.of(), statusCounts(12, 40, 3)));

            search("{}")
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.statusCounts.DRAFT").value(12))
                    .andExpect(jsonPath("$.data.statusCounts.PUBLISHED").value(40))
                    .andExpect(jsonPath("$.data.statusCounts.RETIRED").value(3))
                    .andExpect(jsonPath("$.data.statusCounts.length()").value(3))
                    .andExpect(jsonPath("$.data.totalElements").value(1))
                    .andExpect(jsonPath("$.data.content.length()").value(1));
        }

        @Test
        @DisplayName("a status with no versions is still there, as 0")
        void aStatusWithNoVersionsIsZero() throws Exception {
            when(queries.search(any())).thenReturn(found());

            search("{}")
                    .andExpect(jsonPath("$.data.statusCounts.DRAFT").value(0))
                    .andExpect(jsonPath("$.data.statusCounts.PUBLISHED").value(0))
                    .andExpect(jsonPath("$.data.statusCounts.RETIRED").value(0));
        }

        @Test
        @DisplayName("an empty body, or {}, is the empty request: everything, with the defaults left to the registry")
        void emptyBodyIsTheEmptyRequest() throws Exception {
            when(queries.search(any())).thenReturn(found());

            search(null).andExpect(status().isOk());
            search("{}").andExpect(status().isOk());

            verify(queries, org.mockito.Mockito.times(2)).search(eq(RubricSearchRequest.EMPTY));
        }

        @Test
        @DisplayName("every field of the body reaches the registry as sent")
        void passesTheRequest() throws Exception {
            when(queries.search(any())).thenReturn(found());

            search("""
                    { "status": ["DRAFT", "PUBLISHED"], "dimension": ["CONFORMANCE"], "owner": ["Team A"],
                      "noOwner": true, "search": " vital ", "page": 2, "size": 5, "sort": "rubricId,desc" }
                    """).andExpect(status().isOk());

            verify(queries).search(eq(new RubricSearchRequest(
                    List.of(RubricVersionStatus.DRAFT, RubricVersionStatus.PUBLISHED),
                    List.of(com.lantanagroup.link.validation.enums.PiqiDimension.CONFORMANCE),
                    List.of("Team A"), true, " vital ", 2, 5, "rubricId,desc")));
        }

        @Test
        @DisplayName("the response carries the rubric's title and owner, and only the listed versions with their own")
        void responseShape() throws Exception {
            OffsetDateTime older = OffsetDateTime.parse("2026-12-01T10:00:00Z");
            OffsetDateTime newer = OffsetDateTime.parse("2026-12-03T10:00:00Z");
            RubricVersion draft = version(7L, "piqi.core", "2.0.0", RubricVersionStatus.DRAFT);
            draft.setTitle("Demo v2");
            draft.setOwner("Team B");
            draft.setDimensionsJson("[\"TERMINOLOGY\"]");
            draft.setUpdatedAt(newer);
            RubricVersion retired = version(8L, "piqi.core", "1.0.0", RubricVersionStatus.RETIRED);
            retired.setPublishedAt(older);
            retired.setUpdatedAt(older);
            when(queries.search(any())).thenReturn(
                    new RubricSearchResult(onePage(), Map.of("piqi.core", List.of(draft, retired)),
                            statusCounts(1, 0, 1)));

            search("{}")
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Rubrics fetched successfully"))
                    .andExpect(jsonPath("$.data.content[0].rubricId").value("piqi.core"))
                    .andExpect(jsonPath("$.data.content[0].rubricDescription").value("Demo Rubric"))
                    .andExpect(jsonPath("$.data.content[0].rubricOwner").value("qa"))
                    .andExpect(jsonPath("$.data.content[0].description").doesNotExist())
                    .andExpect(jsonPath("$.data.content[0].updatedAt").value(containsString("2026-12-03")))
                    .andExpect(jsonPath("$.data.content[0].versions", hasSize(2)))
                    .andExpect(jsonPath("$.data.content[0].versions[0].description").value("Demo v2"))
                    .andExpect(jsonPath("$.data.content[0].versions[0].owner").value("Team B"))
                    .andExpect(jsonPath("$.data.content[0].versions[0].rubricVersionId").value(7))
                    .andExpect(jsonPath("$.data.content[0].versions[0].semver").value("2.0.0"))
                    .andExpect(jsonPath("$.data.content[0].versions[0].status").value("DRAFT"))
                    .andExpect(jsonPath("$.data.content[0].versions[0].dimensions[0]").value("TERMINOLOGY"))
                    .andExpect(jsonPath("$.data.content[0].versions[0].retiredFrom").doesNotExist())
                    .andExpect(jsonPath("$.data.content[0].versions[0].checkCount").doesNotExist())
                    .andExpect(jsonPath("$.data.content[0].versions[1].description").doesNotExist())
                    .andExpect(jsonPath("$.data.content[0].versions[1].retiredFrom").value("PUBLISHED"))
                    .andExpect(jsonPath("$.data.page").value(0))
                    .andExpect(jsonPath("$.data.totalElements").value(1));
        }

        @Test
        @DisplayName("an unknown field -> 400 naming it, and no query is run")
        void refusesUnknownField() throws Exception {
            search("{ \"title\": \"qa\" }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid rubric search request"))
                    .andExpect(jsonPath("$.errors[0]").value("unknown property 'title'"));

            verify(queries, never()).search(any());
        }

        @Test
        @DisplayName("an owner that is blank or longer than an owner can be -> 400 naming it, and no query is run")
        void refusesBadOwner() throws Exception {
            search("{ \"owner\": [\"Team A\", \"  \"] }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid rubric search request"))
                    .andExpect(jsonPath("$.errors[0]").value(startsWith("owner[1]:")));
            search("{ \"owner\": [\"" + "o".repeat(129) + "\"] }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(startsWith("owner[0]:")));
            search("{ \"owner\": [null] }").andExpect(status().isBadRequest());

            verify(queries, never()).search(any());
        }

        @Test
        @DisplayName("more owners than any filter takes (20) -> 400, and no query is run")
        void refusesTooManyOwners() throws Exception {
            String owners = IntStream.rangeClosed(1, 21).mapToObj(i -> "\"team " + i + "\"")
                    .collect(Collectors.joining(","));

            search("{ \"owner\": [" + owners + "] }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(startsWith("owner:")));

            verify(queries, never()).search(any());
        }

        @Test
        @DisplayName("a negative page or a size of 0 -> 400 listing each rule broken")
        void refusesBadPaging() throws Exception {
            search("{ \"page\": -1, \"size\": 0 }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid rubric search request"))
                    .andExpect(jsonPath("$.errors", hasSize(2)))
                    .andExpect(jsonPath("$.errors[0]").value(startsWith("page:")))
                    .andExpect(jsonPath("$.errors[1]").value(startsWith("size:")));

            verify(queries, never()).search(any());
        }

        @Test
        @DisplayName("a status or dimension that does not exist -> 400 naming the allowed values")
        void refusesUnknownEnumValue() throws Exception {
            search("{ \"status\": [\"DRAFT\", \"ARCHIVED\"] }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(startsWith("status[1]: 'ARCHIVED' is not one of [DRAFT")));
            search("{ \"dimension\": [\"SPEED\"] }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(startsWith("dimension[0]: 'SPEED' is not one of")));
        }

        @Test
        @DisplayName("a value of the wrong type is a 400 saying what was expected, never converted")
        void refusesValuesOfTheWrongType() throws Exception {
            search("{ \"page\": \"2\" }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid rubric search request"))
                    .andExpect(jsonPath("$.errors[0]").value("page: must be a whole number (got \"2\")"));
            search("{ \"size\": 2.5 }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("size: must be a whole number (got 2.5)"));
            search("{ \"noOwner\": \"true\" }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("noOwner: must be true or false (got \"true\")"));
            search("{ \"noOwner\": 1 }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("noOwner: must be true or false (got 1)"));
            search("{ \"owner\": [5] }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("owner[0]: must be text (got 5)"));
            search("{ \"status\": [0] }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(startsWith("status[0]: '0' is not one of [DRAFT")));

            verify(queries, never()).search(any());
        }

        @Test
        @DisplayName("a null inside status -> 400 rather than a server error")
        void refusesNullStatus() throws Exception {
            search("{ \"status\": [null] }").andExpect(status().isBadRequest());
        }

        @Test
        @DisplayName("a sort the registry refuses -> 400 carrying its message")
        void refusesBadSort() throws Exception {
            when(queries.search(any())).thenThrow(new InvalidRubricRequestException(
                    "Cannot sort by 'owner,asc'; use one of [rubricId, updatedAt]"));

            search("{ \"sort\": \"owner,asc\" }")
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value(startsWith("Cannot sort by 'owner,asc'; use one of")));
        }

        @Test
        @DisplayName("a body that is not JSON, or not an object -> 400")
        void refusesMalformedBody() throws Exception {
            search("{ not json").andExpect(status().isBadRequest());
            search("[]").andExpect(status().isBadRequest());
            search("{ \"page\": \"first\" }").andExpect(status().isBadRequest());
        }
    }

    @Test
    @DisplayName("GET /{rubricId} and /{rubricId}/versions carry check counts")
    void readsCarryCheckCounts() throws Exception {
        List<RubricVersion> versions = List.of(version(7L, "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED));
        when(queries.getRubric("piqi.core")).thenReturn(rubric("piqi.core"));
        when(queries.versionSummaries("piqi.core", null)).thenReturn(versions);
        when(queries.listVersions("piqi.core", null)).thenReturn(versions);
        when(queries.checkCounts(List.of(7L))).thenReturn(Map.of(7L, 4));

        mockMvc.perform(get(BASE + "/piqi.core"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.versions[0].checkCount").value(4))
                // taken from the versions already read, not read again
                .andExpect(jsonPath("$.data.latestPublishedSemver").value("1.0.0"));
        verify(queries, never()).latestPublishedSemver(org.mockito.ArgumentMatchers.anyString());
        mockMvc.perform(get(BASE + "/piqi.core/versions"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data[0].checkCount").value(4));
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("GET /$owners and /$settings")
    class OwnersAndSettings {

        @Test
        @DisplayName("$owners -> 200 with the owners, not read as a rubric id")
        void owners() throws Exception {
            when(queries.listOwners()).thenReturn(List.of("lantana", "lcg"));

            mockMvc.perform(get(BASE + "/$owners"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data[0]").value("lantana"))
                    .andExpect(jsonPath("$.data[1]").value("lcg"));

            verify(queries, never()).getRubric(any());
        }

        @Test
        @DisplayName("$rubric-owners -> 200 with the owners of the versions, not read as a rubric id")
        void rubricOwners() throws Exception {
            when(queries.listVersionOwners()).thenReturn(List.of("Team A", "Team B"));

            mockMvc.perform(get(BASE + "/$rubric-owners"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Rubric owners fetched successfully"))
                    .andExpect(jsonPath("$.data", hasSize(2)))
                    .andExpect(jsonPath("$.data[0]").value("Team A"))
                    .andExpect(jsonPath("$.data[1]").value("Team B"));

            verify(queries, never()).getRubric(any());
            verify(queries, never()).listOwners();
        }

        @Test
        @DisplayName("$settings -> 200 with the settings, not read as a rubric id")
        void settingsRead() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(RubricSettingsDto.builder()
                    .dryRunRequiredForPublish(true)
                    .pipelineRubricId("measure-report-submission-v1")
                    .maxChecks(200)
                    .scoringPolicies(List.of(new RubricSettingsDto.ScoringPolicySetting("piqi-pass-fail", false, false)))
                    .build()));

            mockMvc.perform(get(BASE + "/$settings"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.dryRunRequiredForPublish").value(true))
                    .andExpect(jsonPath("$.data.pipelineRubricId").value("measure-report-submission-v1"))
                    .andExpect(jsonPath("$.data.maxChecks").value(200))
                    .andExpect(jsonPath("$.data.scoringPolicies[0].type").value("piqi-pass-fail"))
                    .andExpect(jsonPath("$.data.scoringPolicies[0].rollupRequired").value(false))
                    .andExpect(jsonPath("$.data.scoringPolicies[0].isNumeric").value(false));

            verify(queries, never()).getRubric(any());
        }
    }

    @Nested
    @DisplayName("GET /$samples, the sample input")
    class Samples {

        // the trailing zero of 98.60 and the accent only survive when the text is written out as stored
        private static final String BUNDLE = "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":["
                + "{\"resource\":{\"resourceType\":\"Observation\",\"id\":\"o1\",\"valueQuantity\":{\"value\":98.60},"
                + "\"note\":\"M\u00fcller\"}}]}";
        private static final String HASH = "9f2c6e1ab4d84f0c8d7a5b3e1c0f2a4d6b8e0a1c3e5f70912b3d4c5e6f708192";

        private void sampleIs(String json) {
            when(samples.get()).thenReturn(new RubricSampleService.Sample(json, HASH));
        }

        private MvcResult read(String ifNoneMatch) throws Exception {
            var request = get(BASE + "/$samples");
            if (ifNoneMatch != null) {
                request.header(HttpHeaders.IF_NONE_MATCH, ifNoneMatch);
            }
            return mockMvc.perform(request).andReturn();
        }

        @Test
        @DisplayName("the bundle is the data of the usual envelope, as JSON and not as a string, with its message")
        void inTheEnvelope() throws Exception {
            sampleIs(BUNDLE);

            mockMvc.perform(get(BASE + "/$samples"))
                    .andExpect(status().isOk())
                    .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_JSON))
                    .andExpect(jsonPath("$.status").value(200))
                    .andExpect(jsonPath("$.message").value("Samples fetched successfully"))
                    .andExpect(jsonPath("$.timestamp").exists())
                    .andExpect(jsonPath("$.data.resourceType").value("Bundle"))
                    .andExpect(jsonPath("$.data.entry[0].resource.id").value("o1"))
                    .andExpect(jsonPath("$.data.entry.length()").value(1));
        }

        @Test
        @DisplayName("the stored text is written out as it is: numbers keep their zeros, and accents are not damaged")
        void writtenAsStored() throws Exception {
            sampleIs(BUNDLE);

            String body = read(null).getResponse().getContentAsString(StandardCharsets.UTF_8);

            assertThat(body).contains("\"data\":" + BUNDLE);
        }

        @Test
        @DisplayName("a pretty-printed sample with Windows line breaks goes out unchanged and is still valid JSON")
        void prettyPrintedText() throws Exception {
            String pretty = "{\r\n  \"resourceType\": \"Bundle\",\r\n  \"total\": 0\r\n}";
            sampleIs(pretty);

            MvcResult result = read(null);

            assertThat(result.getResponse().getContentAsString(StandardCharsets.UTF_8)).contains(pretty);
            assertThat(new ObjectMapper()
                    .readTree(result.getResponse().getContentAsString()).path("data").path("total").asInt(-1)).isZero();
        }

        @Test
        @DisplayName("the ETag is the quoted hash of the sample")
        void carriesTheEtag() throws Exception {
            sampleIs(BUNDLE);

            assertThat(read(null).getResponse().getHeader(HttpHeaders.ETAG)).isEqualTo("\"" + HASH + "\"");
        }

        @Test
        @DisplayName("a read does not touch the registry")
        void doesNotTouchTheRegistry() throws Exception {
            sampleIs(BUNDLE);

            read(null);

            verifyNoInteractions(registry, lifecycle, queries);
        }

        @Test
        @DisplayName("the current ETag in If-None-Match is a 304 with no body and the ETag repeated")
        void notModified() throws Exception {
            sampleIs(BUNDLE);
            String etag = "\"" + HASH + "\"";

            MvcResult result = read(etag);

            assertThat(result.getResponse().getStatus()).isEqualTo(304);
            assertThat(result.getResponse().getContentAsString()).isEmpty();
            assertThat(result.getResponse().getHeader(HttpHeaders.ETAG)).isEqualTo(etag);
        }

        @Test
        @DisplayName("the tag as a weak tag, bare, in a list, or *, all count as current")
        void everyFormOfTheCurrentTag() throws Exception {
            sampleIs(BUNDLE);

            for (String header : new String[]{"W/\"" + HASH + "\"", HASH, "\"other\", \"" + HASH + "\"", "*"}) {
                assertThat(read(header).getResponse().getStatus()).as(header).isEqualTo(304);
            }
        }

        @Test
        @DisplayName("an old tag, a blank header and no header all get the whole sample")
        void anythingElseGetsTheSample() throws Exception {
            sampleIs(BUNDLE);

            for (String header : new String[]{"\"old\"", "", "   ", null}) {
                MvcResult result = read(header);
                assertThat(result.getResponse().getStatus()).as(String.valueOf(header)).isEqualTo(200);
                assertThat(result.getResponse().getContentAsString()).contains("\"resourceType\":\"Bundle\"");
            }
        }

        @Test
        @DisplayName("with no sample loaded it is a 503 \"Sample is unavailable\", and a matching tag does not turn it into a 304")
        void unavailable() throws Exception {
            when(samples.get()).thenThrow(new RubricSampleUnavailableException());

            for (String header : new String[]{null, "*", "\"" + HASH + "\""}) {
                var request = get(BASE + "/$samples");
                if (header != null) {
                    request.header(HttpHeaders.IF_NONE_MATCH, header);
                }
                mockMvc.perform(request)
                        .andExpect(status().isServiceUnavailable())
                        .andExpect(jsonPath("$.status").value(503))
                        .andExpect(jsonPath("$.detail").value("Sample is unavailable"))
                        .andExpect(jsonPath("$.data").doesNotExist());
            }
        }

        @Test
        @DisplayName("a sample over the size limit is a 503 that gives its size and the limit, and a matching tag does not turn it into a 304")
        void tooLarge() throws Exception {
            when(samples.get()).thenThrow(new RubricSampleTooLargeException(12_582_912L, 10_485_760L));

            for (String header : new String[]{null, "*", "\"" + HASH + "\""}) {
                var request = get(BASE + "/$samples");
                if (header != null) {
                    request.header(HttpHeaders.IF_NONE_MATCH, header);
                }
                mockMvc.perform(request)
                        .andExpect(status().isServiceUnavailable())
                        .andExpect(jsonPath("$.status").value(503))
                        .andExpect(jsonPath("$.detail").value(
                                "Sample is too large to send: it is 12582912 bytes and the limit is 10485760 bytes"))
                        .andExpect(jsonPath("$.data").doesNotExist());
            }
        }

        @Test
        @DisplayName("it is only read: any other method is refused")
        void onlyGet() throws Exception {
            sampleIs(BUNDLE);

            mockMvc.perform(post(BASE + "/$samples")).andExpect(status().is4xxClientError());
            mockMvc.perform(delete(BASE + "/$samples")).andExpect(status().is4xxClientError());
        }
    }

    @Nested
    @DisplayName("GET /$settings, ETag and If-None-Match")
    class SettingsEtag {

        private RubricSettingsDto current(int maxChecks) {
            return RubricSettingsDto.builder().dryRunRequiredForPublish(true).maxChecks(maxChecks).build();
        }

        private String etagOf(MvcResult result) {
            return result.getResponse().getHeader(HttpHeaders.ETAG);
        }

        private MvcResult read(String ifNoneMatch) throws Exception {
            var request = get(BASE + "/$settings");
            if (ifNoneMatch != null) {
                request.header(HttpHeaders.IF_NONE_MATCH, ifNoneMatch);
            }
            return mockMvc.perform(request).andReturn();
        }

        @Test
        @DisplayName("a read carries a strong ETag: the quoted SHA-256 of the settings")
        void carriesAnEtag() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));

            MvcResult result = read(null);

            assertEquals(200, result.getResponse().getStatus());
            assertTrue(etagOf(result).matches("\"[0-9a-f]{64}\""), etagOf(result));
            assertTrue(result.getResponse().getContentAsString().contains("Rubric settings fetched successfully"));
        }

        @Test
        @DisplayName("the same settings give the same ETag, on every read")
        void sameSettingsSameEtag() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));

            assertEquals(etagOf(read(null)), etagOf(read(null)));
        }

        @Test
        @DisplayName("the ETag does not move with the timestamp in the envelope")
        void notTheTimestamp() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));
            String first = etagOf(read(null));
            Thread.sleep(5);

            assertEquals(first, etagOf(read(null)));
        }

        @Test
        @DisplayName("another setting value gives another ETag")
        void changedSettingChangesTheEtag() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));
            String before = etagOf(read(null));
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(150)));

            String after = etagOf(read(null));

            assertFalse(before.equals(after));
        }

        @Test
        @DisplayName("If-None-Match holding the current ETag -> 304, no body, the ETag repeated")
        void matchingTagIs304() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));
            String etag = etagOf(read(null));

            MvcResult result = read(etag);

            assertEquals(304, result.getResponse().getStatus());
            assertEquals("", result.getResponse().getContentAsString());
            assertEquals(etag, etagOf(result));
        }

        @Test
        @DisplayName("a weak tag, a bare tag, a list that holds it, and * all match")
        void otherFormsOfAMatch() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));
            String etag = etagOf(read(null));
            String bare = etag.substring(1, etag.length() - 1);

            assertEquals(304, read("W/" + etag).getResponse().getStatus());
            assertEquals(304, read(bare).getResponse().getStatus());
            assertEquals(304, read("\"other\", " + etag + " , W/\"another\"").getResponse().getStatus());
            assertEquals(304, read("*").getResponse().getStatus());
        }

        @Test
        @DisplayName("an ETag from before a setting changed -> 200 with the new settings and the new ETag")
        void staleTagIs200() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));
            String stale = etagOf(read(null));
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(150)));

            MvcResult result = read(stale);

            assertEquals(200, result.getResponse().getStatus());
            assertFalse(stale.equals(etagOf(result)));
            assertTrue(result.getResponse().getContentAsString().contains("\"maxChecks\":150"));
        }

        @Test
        @DisplayName("a tag that is not the current one, an empty header and a blank one -> 200")
        void noMatchIs200() throws Exception {
            when(settings.snapshot()).thenReturn(RubricSettingsService.Snapshot.of(current(200)));

            assertEquals(200, read("\"nope\"").getResponse().getStatus());
            assertEquals(200, read("").getResponse().getStatus());
            assertEquals(200, read("   ").getResponse().getStatus());
            assertEquals(200, read("W/\"nope\", \"also-not\"").getResponse().getStatus());
        }

        @Test
        @DisplayName("etagMatches reads the header as HTTP does")
        void etagMatchesRules() {
            assertTrue(EntityTags.matches("\"a\"", "\"a\""));
            assertTrue(EntityTags.matches("W/\"a\"", "\"a\""));
            assertTrue(EntityTags.matches("a", "\"a\""));
            assertTrue(EntityTags.matches("\"b\",\"a\"", "\"a\""));
            assertTrue(EntityTags.matches(" * ", "\"a\""));
            assertFalse(EntityTags.matches(null, "\"a\""));
            assertFalse(EntityTags.matches("", "\"a\""));
            assertFalse(EntityTags.matches("\"ab\"", "\"a\""));
            assertFalse(EntityTags.matches("\"\"", "\"a\""));
        }
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("POST /$validate")
    class Validate {

        @Test
        @DisplayName("a valid definition -> 200, valid, with its checksum, and nothing is saved")
        void valid() throws Exception {
            when(registry.preview(any())).thenReturn(new DefinitionPreview("sum-1", null, false));

            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON)
                            .content(validJson("piqi.core", "1.0.0")))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Rubric definition is valid"))
                    .andExpect(jsonPath("$.data.valid").value(true))
                    .andExpect(jsonPath("$.data.errors", hasSize(0)))
                    .andExpect(jsonPath("$.data.checksum").value("sum-1"))
                    .andExpect(jsonPath("$.data.rubricExists").value(false))
                    .andExpect(jsonPath("$.data.existingStatus").doesNotExist())
                    .andExpect(jsonPath("$.data.definition.id").value("piqi.core"))
                    .andExpect(jsonPath("$.data.definition.checks[0].parameters.expression").value("Patient.name.exists()"));

            verify(registry, never()).registerVersion(any(), any());
            verify(registry, never()).register(any(), any(), any());
        }

        @Test
        @DisplayName("a weight with a huge exponent -> 200, not valid, and the definition still comes back")
        void hugeWeightIsReported() throws Exception {
            when(registry.preview(any())).thenThrow(new InvalidRubricDefinitionException("Invalid rubric definition",
                    List.of("NUMERIC_VALUE_INVALID: checks[a].weight")));
            String body = validJson("piqi.core", "1.0.0").replaceFirst("\"checks\"\\s*:\\s*\\[\\s*\\{",
                    "\"checks\":[{\"weight\":1e999999999,");
            assertTrue(body.contains("1e999999999"));

            String response = mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON)
                            .content(body))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andReturn().getResponse().getContentAsString();
            assertTrue(response.contains("\"weight\":1E+999999999"), response);
        }

        @Test
        @DisplayName("YAML in -> the definition comes back as JSON")
        void yamlComesBackAsJson() throws Exception {
            when(registry.preview(any())).thenReturn(new DefinitionPreview("sum-1", null, false));

            mockMvc.perform(post(BASE + "/$validate").contentType(YAML).content(VALID_YAML))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(true))
                    .andExpect(jsonPath("$.data.definition.scoringPolicy.type").value("piqi-pass-fail"))
                    .andExpect(jsonPath("$.data.definition.checks[0].id").value("c1"));
        }

        @Test
        @DisplayName("reports the version already registered under the id and semver")
        void reportsExisting() throws Exception {
            RubricVersion existing = version(1L, "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
            when(registry.preview(any())).thenReturn(new DefinitionPreview("sum-1", existing, true));

            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON)
                            .content(validJson("piqi.core", "1.0.0")))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.rubricExists").value(true))
                    .andExpect(jsonPath("$.data.existingStatus").value("PUBLISHED"))
                    .andExpect(jsonPath("$.data.existingChecksum").value("abc123"));
        }

        @Test
        @DisplayName("a definition that breaks the rules -> 200, not valid, with every problem and the definition")
        void invalidDefinition() throws Exception {
            when(registry.preview(any())).thenThrow(new InvalidRubricDefinitionException("Invalid rubric definition",
                    List.of("checks[c1]: FHIRPath expression does not parse", "dimensions: duplicate CONFORMANCE")));
            when(registry.rubricExists("piqi.core")).thenReturn(true);
            when(registry.existingVersion(any()))
                    .thenReturn(Optional.of(version(1L, "piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));

            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON)
                            .content(validJson("piqi.core", "1.0.0")))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Rubric definition is not valid"))
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors", hasSize(2)))
                    .andExpect(jsonPath("$.data.errors[0]").value("checks[c1]: FHIRPath expression does not parse"))
                    .andExpect(jsonPath("$.data.checksum").doesNotExist())
                    .andExpect(jsonPath("$.data.definition.id").value("piqi.core"))
                    .andExpect(jsonPath("$.data.rubricExists").value(true))
                    .andExpect(jsonPath("$.data.existingStatus").value("DRAFT"));
        }

        @Test
        @DisplayName("a field that fails its own constraint -> 200, not valid, and the registry's rules are not run")
        void failsBeanValidation() throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON)
                            .content(validJson("Not A Valid Id", "1.0.0")))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors[0]").value(startsWith("id: ")))
                    .andExpect(jsonPath("$.data.definition.id").value("Not A Valid Id"));

            verify(registry, never()).preview(any());
        }

        @Test
        @DisplayName("a key that is not part of the contract -> 200, not valid, naming the key")
        void unknownKey() throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(YAML).content(VALID_YAML + "colour: blue\n"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors[0]").value(containsString("unknown property 'colour'")))
                    .andExpect(jsonPath("$.data.definition").doesNotExist());
        }

        @Test
        @DisplayName("a body that is not YAML or JSON -> 200, not valid, saying it could not be read")
        void unreadable() throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON).content("{ not json"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors[0]").value(startsWith("Malformed JSON rubric payload")))
                    .andExpect(jsonPath("$.data.definition").doesNotExist());
        }

        @Test
        @DisplayName("a value of the wrong type -> 200, not valid, naming where and what was expected")
        void wrongType() throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON)
                            .content("{\"id\":\"piqi.core\",\"semver\":\"1.0.0\",\"checks\":[{\"id\":\"a\",\"weight\":\"50\"}]}"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors[0]").value("checks[0].weight: must be a number (got \"50\")"))
                    .andExpect(jsonPath("$.data.definition").doesNotExist());
            verifyNoInteractions(registry, lifecycle, queries);
        }

        @Test
        @DisplayName("a JSON body of just null -> 200, not valid, not 500")
        void jsonNull() throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON).content("null"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors[0]").value(startsWith("Malformed JSON rubric payload")))
                    .andExpect(jsonPath("$.data.definition").doesNotExist());
            verifyNoInteractions(registry, lifecycle, queries);
        }

        @ParameterizedTest
        @ValueSource(strings = {"~", "null", "~\n"})
        @DisplayName("a YAML body of just null -> 200, not valid, not 500")
        void yamlNull(String body) throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(YAML).content(body))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors[0]").value(startsWith("Malformed YAML rubric payload")))
                    .andExpect(jsonPath("$.data.definition").doesNotExist());
            verifyNoInteractions(registry, lifecycle, queries);
        }

        @Test
        @DisplayName("no body -> 400")
        void noBody() throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON))
                    .andExpect(status().isBadRequest());
        }

        @Test
        @DisplayName("a content type that is neither JSON nor YAML -> 415")
        void wrongContentType() throws Exception {
            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.TEXT_PLAIN).content("id: x"))
                    .andExpect(status().isUnsupportedMediaType());
        }
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("GET /{rubricId}/versions/{semver}/definition  (export)")
    class Export {

        private RubricVersion stored() throws Exception {
            RubricVersion v = version(1L, "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
            // stored compact, as registering stores it
            v.setDefinitionJson(new ObjectMapper().readTree(validJson("piqi.core", "1.0.0")).toString());
            return v;
        }

        @Test
        @DisplayName("JSON by default, as a file named after the rubric and version")
        void json() throws Exception {
            when(queries.getVersion("piqi.core", "1.0.0")).thenReturn(stored());

            mockMvc.perform(get(BASE + "/piqi.core/versions/1.0.0/definition"))
                    .andExpect(status().isOk())
                    .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_JSON))
                    .andExpect(header().string(HttpHeaders.CONTENT_DISPOSITION,
                            containsString("filename=\"piqi.core-1.0.0.json\"")))
                    // the definition alone, not wrapped in the envelope
                    .andExpect(jsonPath("$.id").value("piqi.core"))
                    .andExpect(jsonPath("$.status").doesNotExist())
                    .andExpect(jsonPath("$.data").doesNotExist());
        }

        @Test
        @DisplayName("YAML when asked for, readable back by the strict reader as the same definition")
        void yamlRoundTrips() throws Exception {
            RubricVersion stored = stored();
            when(queries.getVersion("piqi.core", "1.0.0")).thenReturn(stored);

            MvcResult result = mockMvc.perform(get(BASE + "/piqi.core/versions/1.0.0/definition").accept(YAML))
                    .andExpect(status().isOk())
                    .andExpect(content().contentTypeCompatibleWith(YAML))
                    .andExpect(header().string(HttpHeaders.CONTENT_DISPOSITION,
                            containsString("filename=\"piqi.core-1.0.0.yaml\"")))
                    .andReturn();
            String yaml = result.getResponse().getContentAsString();

            assertFalse(yaml.startsWith("---"), "no document start marker");
            assertTrue(yaml.contains("id: piqi.core"), "plain strings are not quoted");
            // "001" must stay a string: unquoted it would read back as the number 1
            assertTrue(yaml.contains("code: \"001\""), "a string that looks like a number stays quoted: " + yaml);

            YAMLMapper strict = new YAMLMapper();
            strict.enable(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES);
            ObjectMapper json = new ObjectMapper();
            RubricVersionPayloadDto readBack = strict.readValue(yaml, RubricVersionPayloadDto.class);
            assertEquals(json.readTree(stored.getDefinitionJson()), json.valueToTree(readBack));
        }

        @Test
        @DisplayName("the exported YAML is accepted by $validate as it is")
        void exportedYamlValidates() throws Exception {
            when(queries.getVersion("piqi.core", "1.0.0")).thenReturn(stored());
            when(registry.preview(any())).thenReturn(new DefinitionPreview("sum-1", null, true));
            String yaml = mockMvc.perform(get(BASE + "/piqi.core/versions/1.0.0/definition").accept(YAML))
                    .andReturn().getResponse().getContentAsString();

            mockMvc.perform(post(BASE + "/$validate").contentType(YAML).content(yaml))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(true))
                    .andExpect(jsonPath("$.data.definition.checks[0].parameters.code").value("001"));
        }

        @Test
        @DisplayName("unknown version -> 404 in the envelope")
        void notFound() throws Exception {
            when(queries.getVersion("piqi.core", "9.9.9"))
                    .thenThrow(new RubricVersionNotFoundException("piqi.core", "9.9.9"));

            mockMvc.perform(get(BASE + "/piqi.core/versions/9.9.9/definition"))
                    .andExpect(status().isNotFound())
                    .andExpect(jsonPath("$.status").value(404));
        }

        @Test
        @DisplayName("a version stored without a definition -> 404")
        void noStoredDefinition() throws Exception {
            when(queries.getVersion("piqi.core", "1.0.0"))
                    .thenReturn(version(1L, "piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED));

            mockMvc.perform(get(BASE + "/piqi.core/versions/1.0.0/definition")).andExpect(status().isNotFound());
        }
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("POST /{rubricId}/versions  (save preconditions)")
    class SavePreconditions {

        private RubricSavePrecondition savedWith(String ifMatch, String ifNoneMatch) throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version(1L, "piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            var request = post(BASE + "/piqi.core/versions").contentType(MediaType.APPLICATION_JSON)
                    .content(validJson("piqi.core", "1.0.0"));
            if (ifMatch != null) request.header(HttpHeaders.IF_MATCH, ifMatch);
            if (ifNoneMatch != null) request.header(HttpHeaders.IF_NONE_MATCH, ifNoneMatch);
            mockMvc.perform(request).andExpect(status().isCreated());

            ArgumentCaptor<RubricSavePrecondition> precondition = ArgumentCaptor.forClass(RubricSavePrecondition.class);
            verify(registry).register(any(), any(), precondition.capture());
            return precondition.getValue();
        }

        @Test
        @DisplayName("no headers -> no precondition, as before")
        void none() throws Exception {
            assertTrue(savedWith(null, null).isNone());
        }

        @Test
        @DisplayName("If-Match carries the checksum, as an entity tag")
        void ifMatchQuoted() throws Exception {
            RubricSavePrecondition precondition = savedWith("\"abc123\"", null);
            assertEquals("abc123", precondition.expectedChecksum());
            assertFalse(precondition.mustNotExist());
        }

        @Test
        @DisplayName("If-Match is also read bare or as a weak entity tag")
        void ifMatchOtherForms() {
            assertEquals("abc123", EntityTags.precondition("abc123", null).expectedChecksum());
            assertEquals("abc123", EntityTags.precondition("W/\"abc123\"", null).expectedChecksum());
            assertEquals("abc123", EntityTags.precondition("  \"abc123\" ", null).expectedChecksum());
        }

        @Test
        @DisplayName("If-Match: * and a blank If-Match are no precondition")
        void ifMatchAny() {
            assertTrue(EntityTags.precondition("*", null).isNone());
            assertTrue(EntityTags.precondition(" ", null).isNone());
        }

        @Test
        @DisplayName("If-None-Match: * says the version must not exist yet")
        void ifNoneMatch() throws Exception {
            RubricSavePrecondition precondition = savedWith(null, "*");
            assertTrue(precondition.mustNotExist());
            assertNull(precondition.expectedChecksum());
        }

        @Test
        @DisplayName("an If-None-Match that is not * is no precondition")
        void ifNoneMatchOther() {
            assertTrue(EntityTags.precondition(null, "\"abc123\"").isNone());
        }

        @Test
        @DisplayName("a precondition that does not hold -> 412 in the envelope")
        void preconditionFailed() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenThrow(RubricPreconditionFailedException.changed("piqi.core", "1.0.0"));

            mockMvc.perform(post(BASE + "/piqi.core/versions").contentType(MediaType.APPLICATION_JSON)
                            .header(HttpHeaders.IF_MATCH, "\"stale\"")
                            .content(validJson("piqi.core", "1.0.0")))
                    .andExpect(status().isPreconditionFailed())
                    .andExpect(jsonPath("$.status").value(412))
                    .andExpect(jsonPath("$.detail").value(containsString("has been changed since it was read")));
        }
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("DELETE /{rubricId}/versions/{semver}")
    class DeleteDraft {

        @Test
        @DisplayName("a draft -> 204 with no body")
        void deleted() throws Exception {
            mockMvc.perform(delete(BASE + "/piqi.core/versions/1.0.0"))
                    .andExpect(status().isNoContent())
                    .andExpect(content().string(""));

            verify(lifecycle).deleteDraft("piqi.core", "1.0.0", "anonymous", null);
        }

        @Test
        @DisplayName("If-Match carries the checksum of the draft the caller read, read as save reads it")
        void ifMatch() throws Exception {
            mockMvc.perform(delete(BASE + "/piqi.core/versions/1.0.0").header(HttpHeaders.IF_MATCH, "W/\"abc123\""))
                    .andExpect(status().isNoContent());

            verify(lifecycle).deleteDraft("piqi.core", "1.0.0", "anonymous", "abc123");
        }

        @Test
        @DisplayName("a draft saved again since it was read -> 412")
        void changedSinceRead() throws Exception {
            doThrow(RubricPreconditionFailedException.changed("piqi.core", "1.0.0"))
                    .when(lifecycle).deleteDraft(any(), any(), any(), any());

            mockMvc.perform(delete(BASE + "/piqi.core/versions/1.0.0").header(HttpHeaders.IF_MATCH, "\"stale\""))
                    .andExpect(status().isPreconditionFailed());
        }

        @Test
        @DisplayName("a published or retired version -> 409")
        void notADraft() throws Exception {
            doThrow(new RubricLifecycleException("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED, "delete"))
                    .when(lifecycle).deleteDraft(any(), any(), any(), any());

            mockMvc.perform(delete(BASE + "/piqi.core/versions/1.0.0"))
                    .andExpect(status().isConflict())
                    .andExpect(jsonPath("$.detail").value("Cannot delete piqi.core v1.0.0: status is PUBLISHED"));
        }

        @Test
        @DisplayName("unknown version -> 404")
        void notFound() throws Exception {
            doThrow(new RubricVersionNotFoundException("piqi.core", "9.9.9"))
                    .when(lifecycle).deleteDraft(any(), any(), any(), any());

            mockMvc.perform(delete(BASE + "/piqi.core/versions/9.9.9")).andExpect(status().isNotFound());
        }
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("POST /{rubricId}/versions/{semver}/$delete")
    class SoftDeleteDraft {

        @Test
        @DisplayName("a draft -> 204 with no body, soft deleted and not deleted")
        void softDeleted() throws Exception {
            mockMvc.perform(post(BASE + "/piqi.core/versions/1.0.0/$delete"))
                    .andExpect(status().isNoContent())
                    .andExpect(content().string(""));

            verify(lifecycle).softDeleteDraft("piqi.core", "1.0.0", "anonymous", null);
            verify(lifecycle, never()).deleteDraft(any(), any(), any(), any());
        }

        @Test
        @DisplayName("If-Match carries the checksum of the draft the caller read, read as save reads it")
        void ifMatch() throws Exception {
            mockMvc.perform(post(BASE + "/piqi.core/versions/1.0.0/$delete").header(HttpHeaders.IF_MATCH, "W/\"abc123\""))
                    .andExpect(status().isNoContent());

            verify(lifecycle).softDeleteDraft("piqi.core", "1.0.0", "anonymous", "abc123");
        }

        @Test
        @DisplayName("a draft saved again since it was read -> 412")
        void changedSinceRead() throws Exception {
            doThrow(RubricPreconditionFailedException.changed("piqi.core", "1.0.0"))
                    .when(lifecycle).softDeleteDraft(any(), any(), any(), any());

            mockMvc.perform(post(BASE + "/piqi.core/versions/1.0.0/$delete").header(HttpHeaders.IF_MATCH, "\"stale\""))
                    .andExpect(status().isPreconditionFailed());
        }

        @Test
        @DisplayName("a published or retired version -> 409")
        void notADraft() throws Exception {
            doThrow(new RubricLifecycleException("piqi.core", "1.0.0", RubricVersionStatus.RETIRED, "delete"))
                    .when(lifecycle).softDeleteDraft(any(), any(), any(), any());

            mockMvc.perform(post(BASE + "/piqi.core/versions/1.0.0/$delete"))
                    .andExpect(status().isConflict())
                    .andExpect(jsonPath("$.detail").value("Cannot delete piqi.core v1.0.0: status is RETIRED"));
        }

        @Test
        @DisplayName("unknown or already soft deleted version -> 404")
        void notFound() throws Exception {
            doThrow(new RubricVersionNotFoundException("piqi.core", "9.9.9"))
                    .when(lifecycle).softDeleteDraft(any(), any(), any(), any());

            mockMvc.perform(post(BASE + "/piqi.core/versions/9.9.9/$delete")).andExpect(status().isNotFound());
        }

        @Test
        @DisplayName("the existing DELETE still deletes, and does not soft delete")
        void theExistingDeleteIsUnchanged() throws Exception {
            mockMvc.perform(delete(BASE + "/piqi.core/versions/1.0.0")).andExpect(status().isNoContent());

            verify(lifecycle).deleteDraft("piqi.core", "1.0.0", "anonymous", null);
            verify(lifecycle, never()).softDeleteDraft(any(), any(), any(), any());
        }
    }

    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("GET /{rubricId}/versions/{semver}/$validate-id-semver")
    class ValidateIdAndSemver {

        private static final String ROUTE = BASE + "/{rubricId}/versions/{semver}/$validate-id-semver";

        @Test
        @DisplayName("200 in the envelope, with the check the registry made")
        void envelope() throws Exception {
            when(queries.checkIdAndSemver("piqi.core", "1.2.0")).thenReturn(new RubricIdSemverCheckDto(
                    new RubricIdSemverCheckDto.IdCheck("piqi.core", true, true),
                    new RubricIdSemverCheckDto.SemverCheck("1.2.0", true, true, RubricVersionStatus.PUBLISHED),
                    "1.2.1"));

            mockMvc.perform(get(ROUTE, "piqi.core", "1.2.0"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.status").value(200))
                    .andExpect(jsonPath("$.message").value("Rubric id and version checked"))
                    .andExpect(jsonPath("$.timestamp").exists())
                    .andExpect(jsonPath("$.data.id.value").value("piqi.core"))
                    .andExpect(jsonPath("$.data.id.valid").value(true))
                    .andExpect(jsonPath("$.data.id.exists").value(true))
                    .andExpect(jsonPath("$.data.semver.value").value("1.2.0"))
                    .andExpect(jsonPath("$.data.semver.valid").value(true))
                    .andExpect(jsonPath("$.data.semver.exists").value(true))
                    .andExpect(jsonPath("$.data.semver.existingStatus").value("PUBLISHED"))
                    .andExpect(jsonPath("$.data.suggestedSemver").value("1.2.1"))
                    .andExpect(jsonPath("$.errors").doesNotExist());
        }

        @Test
        @DisplayName("existingStatus is left out when the version does not exist, and the false flags are kept")
        void noExistingStatus() throws Exception {
            when(queries.checkIdAndSemver(any(), any())).thenReturn(new RubricIdSemverCheckDto(
                    new RubricIdSemverCheckDto.IdCheck("Bad Id", false, false),
                    new RubricIdSemverCheckDto.SemverCheck("1.2", false, false, null),
                    "1.0.0"));

            mockMvc.perform(get(ROUTE, "Bad Id", "1.2"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.id.valid").value(false))
                    .andExpect(jsonPath("$.data.id.exists").value(false))
                    .andExpect(jsonPath("$.data.semver.valid").value(false))
                    .andExpect(jsonPath("$.data.semver.exists").value(false))
                    .andExpect(jsonPath("$.data.semver.existingStatus").doesNotExist());
        }

        @Test
        @DisplayName("the path values reach the registry decoded and untouched: not trimmed, not normalised")
        void valuesPassedAsTyped() throws Exception {
            when(queries.checkIdAndSemver(any(), any())).thenReturn(new RubricIdSemverCheckDto(
                    new RubricIdSemverCheckDto.IdCheck("x", false, false),
                    new RubricIdSemverCheckDto.SemverCheck("x", false, false, null), "1.0.0"));

            mockMvc.perform(get(ROUTE, " my rubric ", "01.2.3 ")).andExpect(status().isOk());

            verify(queries).checkIdAndSemver(" my rubric ", "01.2.3 ");
        }

        @Test
        @DisplayName("only GET is mapped")
        void onlyGet() throws Exception {
            mockMvc.perform(post(ROUTE, "piqi.core", "1.0.0")).andExpect(status().isMethodNotAllowed());

            verify(queries, never()).checkIdAndSemver(any(), any());
        }
    }
    @Nested
    @DisplayName("POST /$test-checks")
    class TestChecks {

        private static final String ROUTE = BASE + "/$test-checks";
        private static final String ONE_CHECK = """
                {"checks":[{"id":"temp","type":"PLAUSIBILITY","dimension":"PLAUSIBILITY","severityOverride":"ERROR",
                  "ordinal":3,"parameters":{"expression":"Observation.value.ofType(Quantity).value < 43"}}]}""";

        private CheckTestResultDto oneResult() {
            CheckTestResultDto.Finding finding = new CheckTestResultDto.Finding(Severity.ERROR, "fhirpath-assertion-failed",
                    "FHIRPath assertion failed", "Observation/obs-2", "Observation.value.ofType(Quantity).value < 43");
            CheckTestResultDto.ChildResult child = new CheckTestResultDto.ChildResult("a", CheckType.FHIRPATH,
                    CheckTestOutcome.SKIPPED, "could not be resolved", 0, List.of(), null);
            ScoreCardDto score = ScoreCardDto.builder().interpretation(RubricResultStatus.UNACCEPTABLE)
                    .byDimension(Map.of(PiqiDimension.PLAUSIBILITY, RubricResultStatus.UNACCEPTABLE)).build();
            return new CheckTestResultDto("corr-1", RubricResultStatus.UNACCEPTABLE,
                    ScoringPolicyType.PIQI_DIMENSION_SCORECARD, RollupStrategy.WORST_OF, score,
                    SummaryDto.builder().errorCount(1).warningCount(0).informationCount(0).build(),
                    List.of(new CheckTestResultDto.CheckResult("temp",
                    CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY, Severity.ERROR, CheckTestOutcome.FAIL, null, 4,
                    List.of(finding), List.of(child))),
                    new CheckTestResultDto.CheckCounts(2, 0, 1, 0, 0, 1));
        }

        @Test
        @DisplayName("200 in the envelope, with each check's result and the counts")
        void envelope() throws Exception {
            when(checkTests.test(any(), any(), any(), eq("corr-1"))).thenReturn(oneResult());

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).header("X-Correlation-Id", "corr-1")
                            .content(ONE_CHECK))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.status").value(200))
                    .andExpect(jsonPath("$.message").value("Checks tested"))
                    .andExpect(jsonPath("$.timestamp").exists())
                    .andExpect(jsonPath("$.data.correlationId").value("corr-1"))
                    .andExpect(jsonPath("$.data.status").value("UNACCEPTABLE"))
                    .andExpect(jsonPath("$.data.scoringPolicyType").value("PIQI_DIMENSION_SCORECARD"))
                    .andExpect(jsonPath("$.data.scoringPolicyRollup").value("WORST_OF"))
                    .andExpect(jsonPath("$.data.score.interpretation").value("UNACCEPTABLE"))
                    .andExpect(jsonPath("$.data.score.byDimension.PLAUSIBILITY").value("UNACCEPTABLE"))
                    .andExpect(jsonPath("$.data.score.byCheck").doesNotExist())
                    .andExpect(jsonPath("$.data.score.valueInPercentage").doesNotExist())
                    .andExpect(jsonPath("$.data.summary.errorCount").value(1))
                    .andExpect(jsonPath("$.data.results", hasSize(1)))
                    .andExpect(jsonPath("$.data.results[0].checkId").value("temp"))
                    .andExpect(jsonPath("$.data.results[0].type").value("PLAUSIBILITY"))
                    .andExpect(jsonPath("$.data.results[0].dimension").value("PLAUSIBILITY"))
                    .andExpect(jsonPath("$.data.results[0].severity").value("ERROR"))
                    .andExpect(jsonPath("$.data.results[0].outcome").value("FAIL"))
                    .andExpect(jsonPath("$.data.results[0].note").doesNotExist())
                    .andExpect(jsonPath("$.data.results[0].durationMs").value(4))
                    .andExpect(jsonPath("$.data.results[0].findings[0].severity").value("ERROR"))
                    .andExpect(jsonPath("$.data.results[0].findings[0].code").value("fhirpath-assertion-failed"))
                    .andExpect(jsonPath("$.data.results[0].findings[0].message").value("FHIRPath assertion failed"))
                    .andExpect(jsonPath("$.data.results[0].findings[0].location").value("Observation/obs-2"))
                    .andExpect(jsonPath("$.data.results[0].findings[0].expression")
                            .value("Observation.value.ofType(Quantity).value < 43"))
                    .andExpect(jsonPath("$.data.results[0].children[0].checkId").value("a"))
                    .andExpect(jsonPath("$.data.results[0].children[0].outcome").value("SKIPPED"))
                    .andExpect(jsonPath("$.data.results[0].children[0].note").value("could not be resolved"))
                    .andExpect(jsonPath("$.data.results[0].children[0].findings", hasSize(0)))
                    .andExpect(jsonPath("$.data.results[0].children[0].children").doesNotExist())
                    .andExpect(jsonPath("$.data.results[0].children[0].dimension").doesNotExist())
                    .andExpect(jsonPath("$.data.checkCounts.total").value(2))
                    .andExpect(jsonPath("$.data.checkCounts.pass").value(0))
                    .andExpect(jsonPath("$.data.checkCounts.fail").value(1))
                    .andExpect(jsonPath("$.data.checkCounts.skipped").value(0))
                    .andExpect(jsonPath("$.data.checkCounts.error").value(0))
                    .andExpect(jsonPath("$.data.checkCounts.disabled").value(1))
                    .andExpect(jsonPath("$.errors").doesNotExist());
        }

        @Test
        @DisplayName("the checks reach the service as sent, and enabled defaults to true")
        @SuppressWarnings("unchecked")
        void checksAsSent() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenReturn(oneResult());

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content(ONE_CHECK))
                    .andExpect(status().isOk());

            ArgumentCaptor<List<CheckDto>> checks = ArgumentCaptor.forClass(List.class);
            verify(checkTests).test(checks.capture(), any(), isNull(), isNull());
            assertThat(checks.getValue()).singleElement().satisfies(c -> {
                assertThat(c.getId()).isEqualTo("temp");
                assertThat(c.getType()).isEqualTo(CheckType.PLAUSIBILITY);
                assertThat(c.getDimension()).isEqualTo(PiqiDimension.PLAUSIBILITY);
                assertThat(c.getSeverityOverride()).isEqualTo(Severity.ERROR);
                assertThat(c.getOrdinal()).isEqualTo(3);
                assertThat(c.isEnabled()).isTrue();
                assertThat(c.getParameters().path("expression").asText())
                        .isEqualTo("Observation.value.ofType(Quantity).value < 43");
            });
        }

        @Test
        @DisplayName("more checks than allowed is one error, not one for each field each check is missing")
        void tooManyChecks() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[" + "{},".repeat(5_000) + "{}]}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid checks"))
                    .andExpect(jsonPath("$.errors", hasSize(1)))
                    .andExpect(jsonPath("$.errors[0]").value("checks: at most 200 checks are allowed (got 5001)"));
            mockMvc.perform(post(BASE + "/$validate").contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[" + "{},".repeat(5_000) + "{}]}"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.valid").value(false))
                    .andExpect(jsonPath("$.data.errors", hasSize(1)))
                    .andExpect(jsonPath("$.data.errors[0]").value("checks: at most 200 checks are allowed (got 5001)"));

            verify(checkTests, never()).test(any(), any(), any(), any());
        }

        @ParameterizedTest
        @CsvSource(delimiter = '|', quoteCharacter = '`', value = {
                "{'checks':[{'id':'a','weight':5,'WEIGHT':7}]}          | checks[0]: unknown property 'WEIGHT'",
                "{'Checks':[]}                                          | payload: unknown property 'Checks'",
                "{'checks':[{'id':'a','severityOverride':'error'}]}     | checks[0].severityOverride: 'error' is not one of [ERROR, WARNING, INFORMATION]"
        })
        @DisplayName("names in JSON must be exact, capitals included, though the shared mapper ignores them")
        void namesAreExact(String body, String error) throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content(body.replace('\'', '"')))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors", hasSize(1)))
                    .andExpect(jsonPath("$.errors[0]").value(error));
        }

        @ParameterizedTest
        @ValueSource(strings = {"{\"status\":[\"published\"]}", "{\"STATUS\":[\"PUBLISHED\"]}", "{\"dimension\":[\"currency\"]}"})
        @DisplayName("names in a $search body must be exact too")
        void searchNamesAreExact(String body) throws Exception {
            mockMvc.perform(post(BASE + "/$search").contentType(MediaType.APPLICATION_JSON).content(body))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors", hasSize(1)));
        }

        @Test
        @DisplayName("numbers of the scoring policy reach the rules as sent, not rounded")
        void policyNumbersAreExact() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenReturn(oneResult());
            String policy = "{\"warningCredit\":0.500000000000000000001,\"thresholds\":{\"acceptable\":90.0}}";

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[],\"scoringPolicy\":" + policy + "}"))
                    .andExpect(status().isOk());

            ArgumentCaptor<com.fasterxml.jackson.databind.JsonNode> sent =
                    ArgumentCaptor.forClass(com.fasterxml.jackson.databind.JsonNode.class);
            verify(checkTests).test(any(), sent.capture(), any(), any());
            assertThat(sent.getValue()).hasToString(policy);
        }

        @Test
        @DisplayName("a value of the wrong type is quoted only in part when it is long")
        void longWrongValue() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[{\"weight\":\"" + "9".repeat(100_000) + "\"}]}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("checks[0].weight: must be a number (got \""
                            + "9".repeat(30) + "... [100000 characters]\")"));
        }

        @Test
        @DisplayName("a key that is not part of the contract is a 400 naming it, at the top or in a check")
        void unknownKeys() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content("{\"checks\":[],\"rubric\":\"x\"}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid checks"))
                    .andExpect(jsonPath("$.errors[0]").value("payload: unknown property 'rubric'"));
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[{\"id\":\"a\",\"kind\":\"x\"}]}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("checks[0]: unknown property 'kind'"));

            verify(checkTests, never()).test(any(), any(), any(), any());
        }

        @ParameterizedTest
        @CsvSource(delimiter = '|', value = {
                "\"weight\":\"50\"   | checks[0].weight: must be a number (got \"50\")",
                "\"weight\":\"\"     | checks[0].weight: must be a number (got \"\")",
                "\"ordinal\":2.5     | checks[0].ordinal: must be a whole number (got 2.5)",
                "\"ordinal\":\"3\"   | checks[0].ordinal: must be a whole number (got \"3\")",
                "\"enabled\":\"true\"| checks[0].enabled: must be true or false (got \"true\")",
                "\"enabled\":1       | checks[0].enabled: must be true or false (got 1)",
                "\"dimension\":3     | checks[0].dimension: '3' is not one of [CONFORMANCE",
                "\"type\":\"FHIRPATH\",\"id\":123 | checks[0].id: must be text (got 123)"})
        @DisplayName("a check value of the wrong type is a 400 saying what was expected, never converted")
        void refusesValuesOfTheWrongType(String field, String error) throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[{" + (field.contains("\"id\"") ? "" : "\"id\":\"a\",") + field + "}]}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid checks"))
                    .andExpect(jsonPath("$.errors[0]").value(startsWith(error)));

            verify(checkTests, never()).test(any(), any(), any(), any());
        }

        @Test
        @DisplayName("a body that is not JSON, or has a key twice, is a 400")
        void notJson() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content("{\"checks\":[}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail", startsWith("Malformed JSON request: ")));
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content("{\"checks\":[],\"checks\":[]}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail", startsWith("Malformed JSON request: ")));

            verify(checkTests, never()).test(any(), any(), any(), any());
        }

        @Test
        @DisplayName("a check without its required fields, or with a bad id or ordinal, is a 400 listing each, and nothing runs")
        void fieldRules() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content("""
                            {"checks":[{"id":"","ordinal":-1},null]}"""))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid checks"))
                    .andExpect(jsonPath("$.errors", hasSize(6)))
                    .andExpect(jsonPath("$.errors[0]").value("checks[0].dimension: must not be null"))
                    .andExpect(jsonPath("$.errors[1]").value("checks[0].id: must not be blank"))
                    .andExpect(jsonPath("$.errors[2]").value("checks[0].ordinal: must be greater than or equal to 0"))
                    .andExpect(jsonPath("$.errors[3]").value("checks[0].severityOverride: must not be null"))
                    .andExpect(jsonPath("$.errors[4]").value("checks[0].type: must not be null"))
                    .andExpect(jsonPath("$.errors[5]", startsWith("checks[1]")));

            verify(checkTests, never()).test(any(), any(), any(), any());
        }

        @Test
        @DisplayName("an id longer than 128 characters is a 400")
        void idTooLong() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content("{\"checks\":[{\"id\":\""
                            + "x".repeat(129) + "\",\"type\":\"FHIRPATH\",\"dimension\":\"CONFORMANCE\","
                            + "\"severityOverride\":\"ERROR\"}]}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("checks[0].id: size must be between 0 and 128"));
        }

        @ParameterizedTest
        @ValueSource(strings = {"{}", "null", "{\"checks\":null}"})
        @DisplayName("a body without checks reaches the checks' rules, which refuse it")
        void noChecks(String body) throws Exception {
            when(checkTests.test(isNull(), any(), any(), any())).thenThrow(new InvalidRubricDefinitionException("Invalid checks",
                    List.of("checks: at least one check is required")));

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content(body))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("checks: at least one check is required"));
        }

        @Test
        @DisplayName("a check that breaks a rule is a 400 with every problem in errors")
        void ruleBroken() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenThrow(new InvalidRubricDefinitionException("Invalid checks",
                    List.of("checks[temp]: PLAUSIBILITY requires parameters.expression",
                            "checks[temp].parameters: unknown property 'expresion'")));

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content(ONE_CHECK))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.status").value(400))
                    .andExpect(jsonPath("$.detail").value("Invalid checks"))
                    .andExpect(jsonPath("$.errors", hasSize(2)))
                    .andExpect(jsonPath("$.errors[1]").value("checks[temp].parameters: unknown property 'expresion'"));
        }

        @Test
        @DisplayName("no sample to test against is a 500 that does not say more than a server failure")
        void noSample() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenThrow(new IllegalStateException(
                    "The rubric sample is not available to test checks against: Sample is unavailable"));

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content(ONE_CHECK))
                    .andExpect(status().isInternalServerError())
                    .andExpect(jsonPath("$.status").value(500))
                    .andExpect(jsonPath("$.detail").value(ApiProblems.SERVER_ERROR_DETAIL));
        }

        @Test
        @DisplayName("scoringPolicy reaches the service as it was sent, thresholds included")
        void scoringPolicyAsSent() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenReturn(oneResult());

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content(ONE_CHECK.substring(0, ONE_CHECK.length() - 1) + ",\"scoringPolicy\":"
                                    + "{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":80}}}"))
                    .andExpect(status().isOk());

            ArgumentCaptor<JsonNode> policy = ArgumentCaptor.forClass(JsonNode.class);
            verify(checkTests).test(any(), policy.capture(), isNull(), isNull());
            assertThat(policy.getValue().path("type").asText()).isEqualTo("piqi-check-score");
            assertThat(policy.getValue().path("thresholds").path("acceptable").asInt()).isEqualTo(80);
        }

        @Test
        @DisplayName("when no check ran, the scoring fields are left out")
        void noScoreWhenNothingRan() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenReturn(new CheckTestResultDto(null, null, null, null,
                    null, null, List.of(), new CheckTestResultDto.CheckCounts(1, 0, 0, 0, 0, 1)));

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON).content(ONE_CHECK))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.status").doesNotExist())
                    .andExpect(jsonPath("$.data.score").doesNotExist())
                    .andExpect(jsonPath("$.data.summary").doesNotExist())
                    .andExpect(jsonPath("$.data.checkCounts.disabled").value(1));
        }

        @Test
        @DisplayName("the text in bundle reaches the service as it was sent")
        void bundleAsSent() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenReturn(oneResult());
            String bundle = "resourceType: Patient\nid: p1\ngender: male\n";

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content(ONE_CHECK.substring(0, ONE_CHECK.length() - 1)
                                    + ",\"bundle\":\"resourceType: Patient\\nid: p1\\ngender: male\\n\"}"))
                    .andExpect(status().isOk());

            verify(checkTests).test(any(), any(), eq(bundle), isNull());
        }

        @Test
        @DisplayName("bundle must be text, the file as it is, not a JSON object")
        void bundleIsText() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[],\"bundle\":{\"resourceType\":\"Patient\"}}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail", startsWith("Malformed JSON request: ")));

            verify(checkTests, never()).test(any(), any(), any(), any());
        }

        @Test
        @DisplayName("a bundle that cannot be used is a 400 that says why")
        void bundleRefused() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenThrow(new InvalidRubricRequestException(
                    CheckTestInputReader.INVALID_BUNDLE, List.of("bundle: resourceType is required")));

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[],\"bundle\":\"id: p1\"}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid bundle"))
                    .andExpect(jsonPath("$.errors[0]").value("bundle: resourceType is required"));
        }

        @Test
        @DisplayName("a body larger than the other routes take (256 KB) is taken: a bundle can be as large as the sample")
        void largerThanOtherRoutes() throws Exception {
            when(checkTests.test(any(), any(), any(), any())).thenReturn(oneResult());
            String bundle = "a".repeat(300_000);

            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[],\"bundle\":\"" + bundle + "\"}"))
                    .andExpect(status().isOk());

            verify(checkTests).test(any(), any(), eq(bundle), isNull());
        }

        @Test
        @DisplayName("a body over testChecksMaxPayloadBytes (the sample's limit, 10 MB unless set) is a 400, and nothing runs")
        void tooLarge() throws Exception {
            mockMvc.perform(post(ROUTE).contentType(MediaType.APPLICATION_JSON)
                            .content("{\"checks\":[],\"bundle\":\""
                                    + "a".repeat((int) RubricSampleService.DEFAULT_MAX_BYTES) + "\"}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Rubric payload exceeds maximum size of "
                            + RubricSampleService.DEFAULT_MAX_BYTES + " bytes"));

            verify(checkTests, never()).test(any(), any(), any(), any());
        }

        @Test
        @DisplayName("only JSON is taken, and it is not updated in place")
        void jsonAndPostOnly() throws Exception {
            mockMvc.perform(post(ROUTE).contentType("application/yaml").content("checks: []"))
                    .andExpect(status().isUnsupportedMediaType());
            mockMvc.perform(put(ROUTE).contentType(MediaType.APPLICATION_JSON).content("{}"))
                    .andExpect(status().isMethodNotAllowed());

            verify(checkTests, never()).test(any(), any(), any(), any());
        }
    }
}
