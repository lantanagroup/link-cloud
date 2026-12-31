package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import lombok.Builder;
import lombok.Getter;

import java.time.OffsetDateTime;
import java.util.List;

/**
 * The version record without its definition: what saving, publishing and retiring a version return, and what the
 * version lists show. A field with no value is left out.
 */
@Getter
@Builder
@JsonInclude(JsonInclude.Include.NON_NULL)
public class RubricVersionSummaryDto {

    private Long rubricVersionId;
    private String rubricId;
    // the rubric's current description and owner, which track its most recently saved version. Left out where the
    // rubric was not read.
    private String rubricDescription;
    private String rubricOwner;
    private String semver;
    private RubricVersionStatus status;
    // this version's own description and owner
    private String description;
    private String owner;
    private String checksum;
    // Per-version declarative metadata (sourced from the rubric_version row, not the rubric).
    private List<PiqiDimension> dimensions;
    private JsonNode applicableContext;
    private JsonNode scoringPolicy;
    private OffsetDateTime createdAt;
    private String createdBy;
    // when and by whom the definition last changed; publishing and retiring do not move them
    private OffsetDateTime updatedAt;
    private String updatedBy;
    private OffsetDateTime publishedAt;
    private String publishedBy;
    private OffsetDateTime retiredAt;
    private String retiredBy;
    // PUBLISHED or DRAFT, only when the version is RETIRED
    private RubricVersionStatus retiredFrom;
    private OffsetDateTime dryRunCompletedAt;
    private RubricResultStatus dryRunStatus;
    // How many checks the version has. Only on the reads that list versions; absent elsewhere.
    private Integer checkCount;

    public static RubricVersionSummaryDto from(RubricVersion version, ObjectMapper objectMapper) {
        return from(version, null, objectMapper, null);
    }

    public static RubricVersionSummaryDto from(RubricVersion version, ObjectMapper objectMapper, Integer checkCount) {
        return from(version, null, objectMapper, checkCount);
    }

    /**
     * @param rubric the version's rubric, for its current description and owner; null leaves them out
     */
    public static RubricVersionSummaryDto from(RubricVersion version, Rubric rubric, ObjectMapper objectMapper) {
        return from(version, rubric, objectMapper, null);
    }

    private static RubricVersionSummaryDto from(RubricVersion version, Rubric rubric, ObjectMapper objectMapper,
                                                Integer checkCount) {
        return RubricVersionSummaryDto.builder()
                .checkCount(checkCount)
                .rubricVersionId(version.getRubricVersionId())
                .rubricId(version.getRubricId())
                .rubricDescription(rubric != null ? rubric.getTitle() : null)
                .rubricOwner(rubric != null ? rubric.getOwner() : null)
                .semver(version.getSemver())
                .status(version.getStatus())
                .description(version.getTitle())
                .owner(version.getOwner())
                .checksum(version.getChecksum())
                .dimensions(RubricSummaryDto.parseDimensions(version.getDimensionsJson(), objectMapper))
                .applicableContext(RubricDetailDto.parseNode(version.getApplicableContextJson(), objectMapper))
                .scoringPolicy(RubricDetailDto.parseNode(version.getScoringPolicyJson(), objectMapper))
                .createdAt(version.getCreatedAt())
                .createdBy(version.getCreatedBy())
                .updatedAt(version.getUpdatedAt())
                .updatedBy(version.getUpdatedBy())
                .publishedAt(version.getPublishedAt())
                .publishedBy(version.getPublishedBy())
                .retiredAt(version.getRetiredAt())
                .retiredBy(version.getRetiredBy())
                .retiredFrom(version.retiredFrom())
                .dryRunCompletedAt(version.getDryRunCompletedAt())
                .dryRunStatus(version.getDryRunStatus())
                .build();
    }
}
