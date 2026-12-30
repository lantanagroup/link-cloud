package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import org.junit.jupiter.api.Test;

import java.time.OffsetDateTime;

import static org.assertj.core.api.Assertions.assertThat;

class RubricVersionSummaryDtoTest {

    private final ObjectMapper objectMapper = new ObjectMapper();

    @Test
    void fromCopiesScalarFieldsAndParsesTheJsonColumns() {
        OffsetDateTime createdAt = OffsetDateTime.now();
        RubricVersion version = RubricVersion.builder()
                .rubricVersionId(1L)
                .rubricId("piqi.core")
                .semver("1.0.0")
                .status(RubricVersionStatus.PUBLISHED)
                .checksum("abc123")
                .dimensionsJson("[\"CONFORMANCE\"]")
                .applicableContextJson("{\"fhirResources\":[\"Patient\"]}")
                .scoringPolicyJson("{\"type\":\"piqi-dimension-status\",\"rollup\":\"worst-of\"}")
                .createdAt(createdAt)
                .createdBy("qa")
                .build();

        RubricVersionSummaryDto dto = RubricVersionSummaryDto.from(version, objectMapper);

        assertThat(dto.getRubricVersionId()).isEqualTo(1L);
        assertThat(dto.getRubricId()).isEqualTo("piqi.core");
        assertThat(dto.getSemver()).isEqualTo("1.0.0");
        assertThat(dto.getStatus()).isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(dto.getChecksum()).isEqualTo("abc123");
        assertThat(dto.getDimensions()).containsExactly(PiqiDimension.CONFORMANCE);
        assertThat(dto.getApplicableContext().path("fhirResources").get(0).asText()).isEqualTo("Patient");
        assertThat(dto.getScoringPolicy().path("type").asText()).isEqualTo("piqi-dimension-status");
        assertThat(dto.getCreatedAt()).isEqualTo(createdAt);
        assertThat(dto.getCreatedBy()).isEqualTo("qa");
    }

    @Test
    void fromToleratesNullJsonColumnsWithoutThrowing() {
        RubricVersion version = RubricVersion.builder()
                .rubricVersionId(1L).rubricId("piqi.core").semver("1.0.0")
                .status(RubricVersionStatus.DRAFT).checksum("abc123")
                .build();

        RubricVersionSummaryDto dto = RubricVersionSummaryDto.from(version, objectMapper);

        assertThat(dto.getDimensions()).isNull();
        assertThat(dto.getApplicableContext()).isNull();
        assertThat(dto.getScoringPolicy()).isNull();
    }

    @Test
    void fromReturnsTheTitleOwnerAndUpdateAuditOfTheVersionAndTheRubricsCurrentTitleAndOwner() {
        OffsetDateTime createdAt = OffsetDateTime.now().minusDays(1);
        OffsetDateTime updatedAt = OffsetDateTime.now();
        RubricVersion version = RubricVersion.builder()
                .rubricVersionId(1L).rubricId("piqi.core").semver("1.0.0")
                .status(RubricVersionStatus.DRAFT).checksum("abc123")
                .title("Version title").owner("Version owner")
                .createdAt(createdAt).createdBy("author")
                .updatedAt(updatedAt).updatedBy("editor")
                .build();
        Rubric rubric = Rubric.builder().rubricId("piqi.core").title("Rubric title").owner("Rubric owner").build();

        RubricVersionSummaryDto dto = RubricVersionSummaryDto.from(version, rubric, objectMapper);

        assertThat(dto.getRubricDescription()).isEqualTo("Rubric title");
        assertThat(dto.getRubricOwner()).isEqualTo("Rubric owner");
        assertThat(dto.getDescription()).isEqualTo("Version title");
        assertThat(dto.getOwner()).isEqualTo("Version owner");
        assertThat(dto.getCreatedBy()).isEqualTo("author");
        assertThat(dto.getUpdatedAt()).isEqualTo(updatedAt);
        assertThat(dto.getUpdatedBy()).isEqualTo("editor");
        assertThat(dto.getRetiredFrom()).isNull();
    }

    @Test
    void withoutARubricItsTitleAndOwnerAreLeftOut() throws Exception {
        RubricVersion version = RubricVersion.builder()
                .rubricVersionId(1L).rubricId("piqi.core").semver("1.0.0")
                .status(RubricVersionStatus.DRAFT).checksum("abc123").build();

        JsonNode json = objectMapper.valueToTree(RubricVersionSummaryDto.from(version, objectMapper));

        assertThat(json.has("rubricDescription")).isFalse();
        assertThat(json.has("rubricOwner")).isFalse();
        assertThat(json.has("description")).isFalse();
        assertThat(json.has("owner")).isFalse();
        assertThat(json.has("retiredFrom")).isFalse();
        assertThat(json.has("checkCount")).isFalse();
    }

    @Test
    void retiredFromIsWhereTheVersionWasRetiredFrom() {
        RubricVersion published = RubricVersion.builder().rubricId("a").semver("1.0.0")
                .status(RubricVersionStatus.RETIRED).publishedAt(OffsetDateTime.now()).build();
        RubricVersion draft = RubricVersion.builder().rubricId("a").semver("1.1.0")
                .status(RubricVersionStatus.RETIRED).build();

        assertThat(RubricVersionSummaryDto.from(published, objectMapper).getRetiredFrom())
                .isEqualTo(RubricVersionStatus.PUBLISHED);
        assertThat(RubricVersionSummaryDto.from(draft, objectMapper).getRetiredFrom())
                .isEqualTo(RubricVersionStatus.DRAFT);
    }

    @Test
    void jsonFieldsFollowTheContractOrder() throws Exception {
        RubricVersion version = RubricVersion.builder()
                .rubricVersionId(1L).rubricId("a").semver("1.0.0").status(RubricVersionStatus.DRAFT)
                .title("t").owner("o").checksum("c").dimensionsJson("[\"CONFORMANCE\"]")
                .scoringPolicyJson("{\"type\":\"x\"}")
                .createdAt(OffsetDateTime.now()).createdBy("u").updatedAt(OffsetDateTime.now()).updatedBy("u")
                .build();
        Rubric rubric = Rubric.builder().rubricId("a").title("rt").owner("ro").build();

        java.util.List<String> names = new java.util.ArrayList<>();
        objectMapper.findAndRegisterModules()
                .valueToTree(RubricVersionSummaryDto.from(version, rubric, objectMapper)).fieldNames()
                .forEachRemaining(names::add);

        assertThat(names).containsExactly("rubricVersionId", "rubricId", "rubricDescription", "rubricOwner", "semver",
                "status", "description", "owner", "checksum", "dimensions", "scoringPolicy", "createdAt", "createdBy",
                "updatedAt", "updatedBy");
    }
}
