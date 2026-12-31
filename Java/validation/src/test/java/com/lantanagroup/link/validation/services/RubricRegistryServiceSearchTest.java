package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.PipelineRubricConfig;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.models.RubricSearchRequest;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import com.lantanagroup.link.validation.records.RubricSearch;
import com.lantanagroup.link.validation.records.RubricSearchResult;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.data.domain.PageImpl;
import org.springframework.data.domain.Pageable;
import org.springframework.data.domain.Sort;
import org.springframework.data.jpa.domain.Specification;

import java.util.List;
import java.util.Set;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyInt;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.times;
import static org.mockito.Mockito.spy;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

/**
 * {@link RubricRegistryService#search}: which query a search request runs, how it is sorted and paged, and the
 * versions each rubric on the page is listed with. What the queries return is covered against a real database in
 * the sample-data tests; here the repositories are mocks.
 */
class RubricRegistryServiceSearchTest {

    private final RubricRepository rubricRepository = mock(RubricRepository.class);
    private final RubricVersionRepository versionRepository = mock(RubricVersionRepository.class);

    private final RubricRegistryService service = spy(new RubricRegistryService(
            rubricRepository, versionRepository, mock(RubricCheckRepository.class),
            mock(RubricLifecycleEventRepository.class), mock(RubricDefinitionValidator.class), new ObjectMapper(),
            new RubricDryRunConfig(), mock(RubricCacheService.class), new PipelineRubricConfig()));

    private static Rubric rubric(String rubricId) {
        return Rubric.builder().rubricId(rubricId).title(rubricId).build();
    }

    private static RubricVersion version(String rubricId, String semver) {
        return RubricVersion.builder().rubricVersionId((long) (rubricId + semver).hashCode()).rubricId(rubricId)
                .semver(semver).status(RubricVersionStatus.DRAFT).build();
    }

    private static RubricSearchRequest request(String sort, Integer page, Integer size) {
        return new RubricSearchRequest(null, null, null, null, null, page, size, sort);
    }

    private void onePageOfRubrics() {
        when(rubricRepository.findAll(any(Specification.class), any(Pageable.class)))
                .thenAnswer(call -> new PageImpl<>(List.of(rubric("piqi.core")), call.getArgument(1), 1));
    }

    private Pageable pageQueried() {
        ArgumentCaptor<Pageable> pageable = ArgumentCaptor.forClass(Pageable.class);
        verify(rubricRepository).findAll(any(Specification.class), pageable.capture());
        return pageable.getValue();
    }

    @Test
    @DisplayName("the empty request: everything, first page of 20, newest update first")
    void emptyRequestUsesTheDefaults() {
        onePageOfRubrics();

        service.search(RubricSearchRequest.EMPTY);

        RubricSearch everything = new RubricSearch(Set.of(), Set.of(), null, null, Set.of(), false, false);
        verify(service).searchRubricsByLatestVersionUpdate(eq(everything), eq(Sort.Direction.DESC), eq(0), eq(20));
        Pageable page = pageQueried();
        assertThat(page.getPageNumber()).isZero();
        assertThat(page.getPageSize()).isEqualTo(20);
    }

    @Test
    @DisplayName("the filters become one search, trimmed, and the same search picks each rubric's versions")
    void filtersBecomeOneSearch() {
        onePageOfRubrics();

        service.search(new RubricSearchRequest(
                List.of(RubricVersionStatus.DRAFT, RubricVersionStatus.PUBLISHED, RubricVersionStatus.DRAFT),
                List.of(PiqiDimension.CONFORMANCE), List.of(" Team A ", "team a", "Team B"), true, " vital ",
                null, null, null));

        // owners cleaned as a saved owner is and lowercased, once each; titles are not searched
        RubricSearch expected = new RubricSearch(Set.of(RubricVersionStatus.DRAFT, RubricVersionStatus.PUBLISHED),
                Set.of(PiqiDimension.CONFORMANCE), "vital", null, Set.of("team a", "team b"), true, false);
        verify(service).searchRubricsByLatestVersionUpdate(eq(expected), any(), anyInt(), anyInt());
        verify(service).listedVersionsByRubricId(eq(List.of("piqi.core")), eq(expected));
    }

    @Test
    @DisplayName("an id sort is on the id, on the page asked for")
    void sortsById() {
        onePageOfRubrics();

        service.search(request("rubricId,desc", 2, 5));
        Pageable byId = pageQueried();
        assertThat(byId.getPageNumber()).isEqualTo(2);
        assertThat(byId.getPageSize()).isEqualTo(5);
        assertThat(byId.getSort()).isEqualTo(Sort.by(Sort.Order.desc("rubricId")));
    }

    @Test
    @DisplayName("the title is not a sort field any more: a title sort is refused, and nothing is queried")
    void refusesATitleSort() {
        assertThatThrownBy(() -> service.search(request("rubricDescription,asc", null, null)))
                .isInstanceOf(InvalidRubricRequestException.class)
                .hasMessageStartingWith("Cannot sort by 'rubricDescription,asc'; use one of [rubricId, updatedAt]");

        verifyNoInteractions(rubricRepository, versionRepository);
    }

    @Test
    @DisplayName("a sort with no direction is ascending, and the direction is not case sensitive")
    void directionDefaultsToAscending() {
        onePageOfRubrics();

        service.search(request("rubricId", null, null));
        service.search(request(" updatedAt , ASC ", null, null));

        verify(service).searchRubrics(any(), eq(org.springframework.data.domain.PageRequest.of(0, 20,
                Sort.by(Sort.Order.asc("rubricId")))));
        verify(service).searchRubricsByLatestVersionUpdate(any(), eq(Sort.Direction.ASC), anyInt(), anyInt());
    }

    @Test
    @DisplayName("$rubric-owners: each version owner once whatever its case, in alphabetical order with case "
            + "ignored, blank owners left out")
    void versionOwners() {
        when(versionRepository.findDistinctLiveVersionOwners())
                .thenReturn(List.of("team b", "Team A", "Team B", " ", "lcg", "Alpha"));

        assertThat(service.listVersionOwners()).containsExactly("Alpha", "lcg", "Team A", "Team B");
        verifyNoInteractions(rubricRepository);
    }

    @Test
    @DisplayName("a size over 100 is capped at 100")
    void capsTheSize() {
        onePageOfRubrics();

        service.search(request(null, null, 500));

        assertThat(pageQueried().getPageSize()).isEqualTo(100);
    }

    @Test
    @DisplayName("a sort on another field or in another direction is refused, and nothing is queried")
    void refusesABadSort() {
        assertThatThrownBy(() -> service.search(request("owner,asc", null, null)))
                .isInstanceOf(InvalidRubricRequestException.class)
                .hasMessageStartingWith("Cannot sort by 'owner,asc'; use one of [rubricId, updatedAt]");
        assertThatThrownBy(() -> service.search(request("updatedAt,sideways", null, null)))
                .isInstanceOf(InvalidRubricRequestException.class)
                .hasMessage("Cannot sort in direction 'sideways'; use asc or desc");
        assertThatThrownBy(() -> service.search(request("updatedAt,desc,asc", null, null)))
                .isInstanceOf(InvalidRubricRequestException.class);

        verifyNoInteractions(rubricRepository, versionRepository);
    }

    @Test
    @DisplayName("each rubric on the page comes with its listed versions, newest semver first")
    void listsTheVersionsNewestFirst() {
        onePageOfRubrics();
        when(versionRepository.findSummaries(any(Specification.class)))
                .thenReturn(List.of(version("piqi.core", "1.0.0"), version("piqi.core", "2.0.0")));

        RubricSearchResult result = service.search(RubricSearchRequest.EMPTY);

        assertThat(result.rubrics().getContent()).extracting(Rubric::getRubricId).containsExactly("piqi.core");
        assertThat(result.versions().get("piqi.core")).extracting(RubricVersion::getSemver)
                .containsExactly("2.0.0", "1.0.0");
    }

    @Test
    @DisplayName("a page with no rubrics lists no versions and asks the version table nothing")
    void anEmptyPageQueriesNoVersions() {
        when(rubricRepository.findAll(any(Specification.class), any(Pageable.class)))
                .thenAnswer(call -> new PageImpl<Rubric>(List.of(), call.getArgument(1), 0));

        RubricSearchResult result = service.search(RubricSearchRequest.EMPTY);

        assertThat(result.rubrics().getContent()).isEmpty();
        assertThat(result.versions()).isEmpty();
        // no version query for the page; the only thing asked of the version table is the status counts
        verify(versionRepository, never()).findSummaries(any());
        verify(versionRepository).countGroupedByStatus();
    }

    @Test
    @DisplayName("the result carries the version count of every status, from one grouped query, whatever the filters")
    void carriesTheStatusCounts() {
        onePageOfRubrics();
        when(versionRepository.countGroupedByStatus()).thenReturn(List.of(
                new Object[]{RubricVersionStatus.PUBLISHED, 40L},
                new Object[]{RubricVersionStatus.DRAFT, 12L},
                new Object[]{RubricVersionStatus.RETIRED, 3L}));

        RubricSearchRequest filtered = new RubricSearchRequest(
                List.of(RubricVersionStatus.DRAFT), null, null, null, "vital", null, null, null);
        RubricSearchResult result = service.search(filtered);

        assertThat(result.statusCounts()).containsEntry(RubricVersionStatus.DRAFT, 12L)
                .containsEntry(RubricVersionStatus.PUBLISHED, 40L)
                .containsEntry(RubricVersionStatus.RETIRED, 3L)
                .hasSize(3);
        verify(versionRepository, times(1)).countGroupedByStatus();
    }

    @Test
    @DisplayName("a status with no versions is present with 0, and so is every status when the table is empty")
    void statusesWithNoVersionsAreZero() {
        when(versionRepository.countGroupedByStatus()).thenReturn(
                List.<Object[]>of(new Object[]{RubricVersionStatus.DRAFT, 2L}));
        assertThat(service.versionStatusCounts())
                .containsEntry(RubricVersionStatus.DRAFT, 2L)
                .containsEntry(RubricVersionStatus.PUBLISHED, 0L)
                .containsEntry(RubricVersionStatus.RETIRED, 0L);

        when(versionRepository.countGroupedByStatus()).thenReturn(List.of());
        assertThat(service.versionStatusCounts().values()).containsExactly(0L, 0L, 0L);
    }

    @Test
    @DisplayName("the counts come back in status order, DRAFT then PUBLISHED then RETIRED")
    void inStatusOrder() {
        when(versionRepository.countGroupedByStatus()).thenReturn(List.<Object[]>of(
                new Object[]{RubricVersionStatus.RETIRED, 1L}, new Object[]{RubricVersionStatus.DRAFT, 1L}));
        assertThat(service.versionStatusCounts().keySet()).containsExactly(
                RubricVersionStatus.DRAFT, RubricVersionStatus.PUBLISHED, RubricVersionStatus.RETIRED);
    }
}
