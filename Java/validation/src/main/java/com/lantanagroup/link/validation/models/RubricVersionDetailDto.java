package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.utils.StoredDefinitions;
import com.lantanagroup.link.validation.records.RubricVersionKey;
import lombok.Builder;
import lombok.Getter;

import java.time.OffsetDateTime;
import java.util.List;

/**
 * One version, for the version detail screen. The top-level fields describe the version record; {@code definition}
 * is the rubric document as it was saved (a {@code title} saved before the rename is given as {@code description}).
 * A field with no value is left out.
 */
@Getter
@Builder
@JsonInclude(JsonInclude.Include.NON_NULL)
public class RubricVersionDetailDto {

    private Long rubricVersionId;
    private String rubricId;
    // the rubric's current description and owner, which track its most recently saved version
    private String rubricDescription;
    private String rubricOwner;
    private String semver;
    private RubricVersionStatus status;
    // this version's own description and owner
    private String description;
    private String owner;
    private String checksum;
    private OffsetDateTime createdAt;
    private String createdBy;
    private OffsetDateTime updatedAt;
    private String updatedBy;
    private OffsetDateTime publishedAt;
    private String publishedBy;
    private OffsetDateTime retiredAt;
    private String retiredBy;
    private RubricVersionStatus retiredFrom;
    private OffsetDateTime dryRunCompletedAt;
    private RubricResultStatus dryRunStatus;
    // includes the checks; null for versions saved before definitions were stored
    private JsonNode definition;
    // the semver and status of every version of the rubric, this one included, newest first. Only on the read of
    // one version; absent elsewhere.
    private List<RubricVersionKey> rubricVersions;

    /**
     * @param rubric the version's rubric, for its current description and owner; null leaves them out
     */
    public static RubricVersionDetailDto from(RubricVersion version, Rubric rubric, ObjectMapper objectMapper) {
        return from(version, rubric, null, objectMapper);
    }

    /**
     * @param rubric         the version's rubric, for its current description and owner; null leaves them out
     * @param rubricVersions every version of the rubric with its status, newest first; null leaves them out
     */
    public static RubricVersionDetailDto from(RubricVersion version, Rubric rubric,
                                              List<RubricVersionKey> rubricVersions, ObjectMapper objectMapper) {
        return RubricVersionDetailDto.builder()
                .rubricVersionId(version.getRubricVersionId())
                .rubricId(version.getRubricId())
                .rubricDescription(rubric != null ? rubric.getTitle() : null)
                .rubricOwner(rubric != null ? rubric.getOwner() : null)
                .semver(version.getSemver())
                .status(version.getStatus())
                .description(version.getTitle())
                .owner(version.getOwner())
                .checksum(version.getChecksum())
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
                .definition(StoredDefinitions.withDescription(
                        RubricDetailDto.parseNode(version.getDefinitionJson(), objectMapper)))
                .rubricVersions(rubricVersions)
                .build();
    }
}
