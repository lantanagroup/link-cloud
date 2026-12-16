package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.enums.Severity;
import org.junit.jupiter.api.Test;

import java.time.OffsetDateTime;
import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;

class RubricVersionDetailDtoTest {

    private final ObjectMapper objectMapper = new ObjectMapper();

    private static RubricVersion version() {
        return RubricVersion.builder()
                .rubricVersionId(1L)
                .rubricId("piqi.core")
                .semver("1.0.0")
                .status(RubricVersionStatus.PUBLISHED)
                .checksum("abc123")
                .definitionJson("{\"id\":\"piqi.core\"}")
                .build();
    }

    @Test
    void fromCopiesVersionScalarFieldsAndParsesTheDefinitionJson() {
        RubricVersionDetailDto dto = RubricVersionDetailDto.from(version(), null, List.of(), objectMapper);

        assertThat(dto.getRubricVersionId()).isEqualTo(1L);
        assertThat(dto.getRubricId()).isEqualTo("piqi.core");
        assertThat(dto.getSemver()).isEqualTo("1.0.0");
        assertThat(dto.getStatus()).isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(dto.getChecksum()).isEqualTo("abc123");
        assertThat(dto.getDefinition().path("id").asText()).isEqualTo("piqi.core");
    }

    @Test
    void fromMapsEachCheckIncludingItsParsedParameters() {
        RubricCheck check = RubricCheck.builder()
                .checkLocalId("c1")
                .type(CheckType.FHIRPATH)
                .dimension(PiqiDimension.CONFORMANCE)
                .parametersJson("{\"expression\":\"Patient.name.exists()\"}")
                .severityOverride(Severity.ERROR)
                .ordinal(0)
                .enabled(true)
                .build();

        RubricVersionDetailDto dto = RubricVersionDetailDto.from(version(), null, List.of(check), objectMapper);

        assertThat(dto.getChecks()).hasSize(1);
        CheckDto checkDto = dto.getChecks().get(0);
        assertThat(checkDto.getId()).isEqualTo("c1");
        assertThat(checkDto.getType()).isEqualTo(CheckType.FHIRPATH);
        assertThat(checkDto.getDimension()).isEqualTo(PiqiDimension.CONFORMANCE);
        assertThat(checkDto.getParameters().path("expression").asText()).isEqualTo("Patient.name.exists()");
        assertThat(checkDto.getSeverityOverride()).isEqualTo(Severity.ERROR);
        assertThat(checkDto.getOrdinal()).isEqualTo(0);
        assertThat(checkDto.isEnabled()).isTrue();
    }

    @Test
    void fromToleratesACheckWithNoParametersJson() {
        RubricCheck check = RubricCheck.builder()
                .checkLocalId("c1").type(CheckType.CUSTOM).dimension(PiqiDimension.CONFORMANCE)
                .enabled(true).build();

        RubricVersionDetailDto dto = RubricVersionDetailDto.from(version(), null, List.of(check), objectMapper);

        assertThat(dto.getChecks().get(0).getParameters()).isNull();
    }

    @Test
    void fromCopiesTheRubricsCurrentTitleAndOwnerAndTheVersionsOwnAuditFields() {
        OffsetDateTime createdAt = OffsetDateTime.parse("2026-12-01T10:00:00Z");
        OffsetDateTime updatedAt = OffsetDateTime.parse("2026-12-02T10:00:00Z");
        RubricVersion version = version();
        version.setTitle("Core v1");
        version.setOwner("Team A");
        version.setCreatedAt(createdAt);
        version.setCreatedBy("creator");
        version.setUpdatedAt(updatedAt);
        version.setUpdatedBy("editor");
        Rubric rubric = Rubric.builder().rubricId("piqi.core").title("Core").owner("Team B").build();

        RubricVersionDetailDto dto = RubricVersionDetailDto.from(version, rubric, List.of(), objectMapper);

        assertThat(dto.getRubricTitle()).isEqualTo("Core");
        assertThat(dto.getRubricOwner()).isEqualTo("Team B");
        assertThat(dto.getTitle()).isEqualTo("Core v1");
        assertThat(dto.getOwner()).isEqualTo("Team A");
        assertThat(dto.getCreatedAt()).isEqualTo(createdAt);
        assertThat(dto.getCreatedBy()).isEqualTo("creator");
        assertThat(dto.getUpdatedAt()).isEqualTo(updatedAt);
        assertThat(dto.getUpdatedBy()).isEqualTo("editor");
    }

    @Test
    void retiredFromIsPublishedWhenTheVersionHadBeenPublishedAndDraftOtherwise() {
        RubricVersion wasPublished = version();
        wasPublished.setStatus(RubricVersionStatus.RETIRED);
        wasPublished.setPublishedAt(OffsetDateTime.now());
        RubricVersion wasDraft = version();
        wasDraft.setStatus(RubricVersionStatus.RETIRED);

        assertThat(RubricVersionDetailDto.from(wasPublished, null, List.of(), objectMapper).getRetiredFrom())
                .isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(RubricVersionDetailDto.from(wasDraft, null, List.of(), objectMapper).getRetiredFrom())
                .isEqualTo(RubricVersionStatus.DRAFT);
        assertThat(RubricVersionDetailDto.from(version(), null, List.of(), objectMapper).getRetiredFrom()).isNull();
    }

    @Test
    void emptyFieldsAndAMissingDefinitionAreLeftOutOfTheJson() throws Exception {
        RubricVersion version = version();
        version.setDefinitionJson(null);

        JsonNode json = objectMapper.valueToTree(RubricVersionDetailDto.from(version, null, List.of(), objectMapper));

        assertThat(json.has("rubricId")).isTrue();
        assertThat(json.has("definition")).isFalse();
        assertThat(json.has("title")).isFalse();
        assertThat(json.has("rubricTitle")).isFalse();
        assertThat(json.has("retiredFrom")).isFalse();
        assertThat(json.has("dryRunStatus")).isFalse();
        assertThat(json.has("checks")).isFalse();
    }
}
