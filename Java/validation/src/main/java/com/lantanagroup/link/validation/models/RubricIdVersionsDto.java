package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;

import java.util.List;

/**
 * A rubric id the id search found, with every version it has.
 *
 * @param rubricId the rubric id
 * @param versions every version of the rubric, whatever its status, newest first
 */
public record RubricIdVersionsDto(String rubricId, List<Version> versions) {

    /**
     * @param semver      the version, as stored
     * @param description the version's own description; left out when it has none
     */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public record Version(String semver, String description) {
    }
}
