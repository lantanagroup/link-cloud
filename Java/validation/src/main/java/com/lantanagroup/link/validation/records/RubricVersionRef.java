package com.lantanagroup.link.validation.records;

/**
 * A version's rubric id, semver and description alone, for a caller that needs to know which versions exist without
 * reading their definitions.
 *
 * @param rubricId the rubric the version belongs to
 * @param semver   the version, as stored
 * @param description the version's own description, or null
 */
public record RubricVersionRef(String rubricId, String semver, String description) {
}
