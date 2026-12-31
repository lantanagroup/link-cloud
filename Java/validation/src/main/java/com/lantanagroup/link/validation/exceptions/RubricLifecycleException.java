package com.lantanagroup.link.validation.exceptions;


import com.lantanagroup.link.validation.enums.RubricVersionStatus;

public class RubricLifecycleException extends RuntimeException {
    public RubricLifecycleException(String rubricId, String semver, RubricVersionStatus from, String action) {
        super("Cannot " + action + " " + rubricId + " v" + semver + ": status is " + from);
    }

    private RubricLifecycleException(String message) {
        super(message);
    }

    /** Only a published version is retired: a draft that is not wanted is deleted. */
    public static RubricLifecycleException draftNotRetirable(String rubricId, String semver) {
        return new RubricLifecycleException("Cannot retire " + rubricId + " v" + semver
                + ": status is DRAFT; only a PUBLISHED version can be retired, delete a draft instead");
    }

    /**
     * The draft's definition was replaced while it was being published, so what was checked is not what would be
     * published.
     */
    public static RubricLifecycleException changedWhilePublishing(String rubricId, String semver) {
        return new RubricLifecycleException("Cannot publish " + rubricId + " v" + semver
                + ": its definition was changed while it was being published; review it, "
                + "and dry-run it if required, then publish again");
    }
}
