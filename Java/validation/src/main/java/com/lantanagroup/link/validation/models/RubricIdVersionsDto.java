package com.lantanagroup.link.validation.models;

import java.util.List;

/**
 * A rubric id the id search found, with the semver of every version it has.
 *
 * @param rubricId the rubric id
 * @param versions every version of the rubric, whatever its status, newest first
 */
public record RubricIdVersionsDto(String rubricId, List<String> versions) {
}
