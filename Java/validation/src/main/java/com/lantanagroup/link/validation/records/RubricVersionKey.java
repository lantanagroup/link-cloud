package com.lantanagroup.link.validation.records;

import com.lantanagroup.link.validation.enums.RubricVersionStatus;

/**
 * A version's semver and status alone, for a caller that needs to know which versions a rubric has without reading
 * their definitions.
 *
 * @param semver the version, as stored
 * @param status its status
 */
public record RubricVersionKey(String semver, RubricVersionStatus status) {
}
