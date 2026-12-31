package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import org.junit.jupiter.api.Test;

import java.time.OffsetDateTime;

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
        RubricVersionDetailDto dto = RubricVersionDetailDto.from(version(), null, objectMapper);

        assertThat(dto.getRubricVersionId()).isEqualTo(1L);
        assertThat(dto.getRubricId()).isEqualTo("piqi.core");
        assertThat(dto.getSemver()).isEqualTo("1.0.0");
        assertThat(dto.getStatus()).isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(dto.getChecksum()).isEqualTo("abc123");
        assertThat(dto.getDefinition().path("id").asText()).isEqualTo("piqi.core");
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

        RubricVersionDetailDto dto = RubricVersionDetailDto.from(version, rubric, objectMapper);

        assertThat(dto.getRubricDescription()).isEqualTo("Core");
        assertThat(dto.getRubricOwner()).isEqualTo("Team B");
        assertThat(dto.getDescription()).isEqualTo("Core v1");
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

        assertThat(RubricVersionDetailDto.from(wasPublished, null, objectMapper).getRetiredFrom())
                .isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(RubricVersionDetailDto.from(wasDraft, null, objectMapper).getRetiredFrom())
                .isEqualTo(RubricVersionStatus.DRAFT);
        assertThat(RubricVersionDetailDto.from(version(), null, objectMapper).getRetiredFrom()).isNull();
    }

    @Test
    void emptyFieldsAndAMissingDefinitionAreLeftOutOfTheJson() throws Exception {
        RubricVersion version = version();
        version.setDefinitionJson(null);

        JsonNode json = objectMapper.valueToTree(RubricVersionDetailDto.from(version, null, objectMapper));

        assertThat(json.has("rubricId")).isTrue();
        assertThat(json.has("definition")).isFalse();
        assertThat(json.has("description")).isFalse();
        assertThat(json.has("rubricDescription")).isFalse();
        assertThat(json.has("retiredFrom")).isFalse();
        assertThat(json.has("dryRunStatus")).isFalse();
        assertThat(json.has("checks")).isFalse();
    }
}
