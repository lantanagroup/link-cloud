package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.PipelineRubricConfig;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.models.RubricIdSemverCheckDto;
import com.lantanagroup.link.validation.providers.RubricCacheService;
import com.lantanagroup.link.validation.records.RubricVersionKey;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricLifecycleEventRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

import java.util.Arrays;
import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.verifyNoMoreInteractions;
import static org.mockito.Mockito.when;

/**
 * {@link RubricRegistryService#checkIdAndSemver}: which queries it runs, and the suggested version in the cases a
 * real database is not seeded with. What it answers on real data is covered in the sample-data test.
 */
class RubricRegistryServiceIdSemverCheckTest {

    private static final String ID = "piqi.core";

    private final RubricRepository rubricRepository = mock(RubricRepository.class);
    private final RubricVersionRepository versionRepository = mock(RubricVersionRepository.class);

    private final RubricRegistryService service = new RubricRegistryService(
            rubricRepository, versionRepository, mock(RubricCheckRepository.class),
            mock(RubricLifecycleEventRepository.class), mock(RubricDefinitionValidator.class), new ObjectMapper(),
            new RubricDryRunConfig(), mock(RubricCacheService.class), new PipelineRubricConfig());

    private void rubricWith(String... semvers) {
        when(rubricRepository.existsWithLiveVersionById(ID)).thenReturn(true);
        when(versionRepository.findKeysByRubricId(ID)).thenReturn(Arrays.stream(semvers)
                .map(s -> new RubricVersionKey(s, RubricVersionStatus.DRAFT))
                .toList());
    }

    private String suggested(String... semvers) {
        rubricWith(semvers);
        return service.checkIdAndSemver(ID, "1.0.0").suggestedSemver();
    }

    @ParameterizedTest(name = "{0} -> {1}")
    @CsvSource(delimiter = '|', value = {
            "1.0.0                                 | 1.0.1",
            "1.0.0,1.2.3                           | 1.2.4",
            "1.9.0,1.10.0                          | 1.10.1",
            "2.0.0,10.0.0,9.9.9                    | 10.0.1",
            // the patch is at its largest: the minor is bumped instead
            "1.2.9223372036854775807               | 1.3.0",
            // patch and minor at their largest: the major
            "1.9223372036854775807.9223372036854775807 | 2.0.0",
    })
    void suggestion(String semvers, String expected) {
        assertThat(suggested(semvers.split(","))).isEqualTo(expected);
    }

    @Test
    @DisplayName("a patch bump over 32 characters is not offered: the minor bump is, which is shorter")
    void suggestionStaysWithin32Characters() {
        // 32 characters; its patch plus one gains a digit, which would make 33
        String highest = "1." + "9".repeat(11) + "." + "9".repeat(18);
        assertThat(highest).hasSize(32);

        String s = suggested(highest);

        assertThat(s).isEqualTo("1.1" + "0".repeat(11) + ".0").hasSizeLessThanOrEqualTo(32);
    }

    @Test
    @DisplayName("stored values that are not versions are skipped; with nothing else, 1.0.0")
    void unparseableStoredValuesAreSkipped() {
        assertThat(suggested("legacy", "1.2", "3.0.0")).isEqualTo("3.0.1");
        assertThat(suggested("legacy", "")).isEqualTo("1.0.0");
    }

    @Test
    @DisplayName("nothing higher can be offered when even the major is at its largest")
    void nothingHigher() {
        assertThat(suggested("9223372036854775807.9223372036854775807.9223372036854775807")).isNull();
    }

    @Test
    @DisplayName("a rubric that exists: one existence check and one query for the semver and status of its versions, "
            + "and the full versions with their definitions are never loaded")
    void queriesForAnExistingRubric() {
        rubricWith("1.0.0");

        service.checkIdAndSemver(ID, "1.0.0");

        verify(rubricRepository).existsWithLiveVersionById(ID);
        verify(versionRepository).findKeysByRubricId(ID);
        verifyNoMoreInteractions(rubricRepository, versionRepository);
    }

    @Test
    @DisplayName("a rubric that does not exist: its versions are not queried")
    void noVersionQueryForAMissingRubric() {
        when(rubricRepository.existsWithLiveVersionById(ID)).thenReturn(false);

        RubricIdSemverCheckDto check = service.checkIdAndSemver(ID, "1.0.0");

        assertThat(check.id().exists()).isFalse();
        assertThat(check.suggestedSemver()).isEqualTo("1.0.0");
        verify(versionRepository, never()).findKeysByRubricId(any());
    }

    @Test
    @DisplayName("an invalid id is not looked up at all")
    void invalidIdIsNotLookedUp() {
        RubricIdSemverCheckDto check = service.checkIdAndSemver("Not Valid", "1.0.0");

        assertThat(check.id().valid()).isFalse();
        assertThat(check.id().exists()).isFalse();
        verifyNoInteractions(rubricRepository, versionRepository);
    }

    @Test
    @DisplayName("an invalid semver is not matched against the versions, even one stored in that very form")
    void invalidSemverIsNotMatched() {
        rubricWith("1.2", "1.0.0");

        RubricIdSemverCheckDto check = service.checkIdAndSemver(ID, "1.2");

        assertThat(check.semver().valid()).isFalse();
        assertThat(check.semver().exists()).isFalse();
        assertThat(check.semver().existingStatus()).isNull();
    }

    @Test
    @DisplayName("a valid semver is matched in its normalised form, and echoed as typed")
    void normalisedMatch() {
        rubricWith("1.2.3");

        RubricIdSemverCheckDto check = service.checkIdAndSemver(ID, "01.002.3");

        assertThat(check.semver().value()).isEqualTo("01.002.3");
        assertThat(check.semver().exists()).isTrue();
        assertThat(check.semver().existingStatus()).isEqualTo(RubricVersionStatus.DRAFT);
    }

    @Test
    @DisplayName("null values are invalid, not an error")
    void nulls() {
        RubricIdSemverCheckDto check = service.checkIdAndSemver(null, null);

        assertThat(check.id().valid()).isFalse();
        assertThat(check.semver().valid()).isFalse();
        assertThat(check.suggestedSemver()).isEqualTo("1.0.0");
        assertThat(List.of(check.id().exists(), check.semver().exists())).containsOnly(false);
    }
}
