package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import lombok.Builder;
import lombok.Getter;

import java.time.OffsetDateTime;
import java.util.Comparator;
import java.util.List;
import java.util.Objects;

/**
 * One rubric in the result of {@code POST /rubrics/$search}, with only the versions the search listed. A field with
 * no value is left out.
 */
@Getter
@Builder
@JsonInclude(JsonInclude.Include.NON_NULL)
public class RubricSearchResultDto {

    private String rubricId;
    // the rubric's current description and owner, which track its most recently saved version
    private String rubricDescription;
    private String rubricOwner;
    private List<Version> versions;
    private OffsetDateTime createdAt;
    // the newest updatedAt among the listed versions, which is what the list sorts on
    private OffsetDateTime updatedAt;

    /**
     * @param versions the versions the search listed for this rubric, in the order to show them
     */
    public static RubricSearchResultDto from(Rubric rubric, List<RubricVersion> versions, ObjectMapper objectMapper) {
        return RubricSearchResultDto.builder()
                .rubricId(rubric.getRubricId())
                .rubricDescription(rubric.getTitle())
                .rubricOwner(rubric.getOwner())
                .versions(versions.stream().map(v -> Version.from(v, objectMapper)).toList())
                .createdAt(rubric.getCreatedAt())
                .updatedAt(versions.stream()
                        .map(RubricVersion::getUpdatedAt)
                        .filter(Objects::nonNull)
                        .max(Comparator.naturalOrder())
                        .orElse(null))
                .build();
    }

    /**
     * A listed version.
     */
    @Getter
    @Builder
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public static class Version {

        // the version's own description and owner
        private String description;
        private String owner;
        private Long rubricVersionId;
        private String semver;
        private RubricVersionStatus status;
        private List<PiqiDimension> dimensions;
        private OffsetDateTime updatedAt;
        private RubricVersionStatus retiredFrom;

        static Version from(RubricVersion version, ObjectMapper objectMapper) {
            return Version.builder()
                    .description(version.getTitle())
                    .owner(version.getOwner())
                    .rubricVersionId(version.getRubricVersionId())
                    .semver(version.getSemver())
                    .status(version.getStatus())
                    .dimensions(RubricSummaryDto.parseDimensions(version.getDimensionsJson(), objectMapper))
                    .updatedAt(version.getUpdatedAt())
                    .retiredFrom(version.retiredFrom())
                    .build();
        }
    }
}
