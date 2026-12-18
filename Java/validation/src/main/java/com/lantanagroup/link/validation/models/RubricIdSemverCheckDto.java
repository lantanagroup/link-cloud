package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;

/**
 * What the id and semver being typed for a new version come to (N2): whether each has the form a save accepts,
 * whether it is already taken, and the next free version to offer. A bad form is an answer here, not an error.
 *
 * @param id              the rubric id
 * @param semver          the version
 * @param suggestedSemver the highest existing version with its patch number plus one, or {@code 1.0.0} when the
 *                        rubric has no versions
 */
@JsonInclude(JsonInclude.Include.NON_NULL)
public record RubricIdSemverCheckDto(IdCheck id, SemverCheck semver, String suggestedSemver) {

    /**
     * @param value  the id as it was sent
     * @param valid  3 to 128 characters of lowercase letters and digits, in segments joined by {@code .} or {@code -}
     * @param exists a rubric with this id is already registered
     */
    public record IdCheck(String value, boolean valid, boolean exists) {
    }

    /**
     * @param value          the version as it was sent
     * @param valid          MAJOR.MINOR.PATCH only, at most 32 characters, and not 0.0.0
     * @param exists         this version is already registered for this rubric; false when the rubric does not exist
     * @param existingStatus the status of that version; only present when {@code exists} is true
     */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public record SemverCheck(String value, boolean valid, boolean exists, RubricVersionStatus existingStatus) {
    }
}
