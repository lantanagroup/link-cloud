package com.lantanagroup.link.validation.enums;

/** How a check did when it was tried against the sample. */
public enum CheckTestOutcome {
    /** It ran and nothing it found fails it: no findings, or only ones scoring accepts. */
    PASS,
    /** It ran and its findings fail it. */
    FAIL,
    /** It could not be evaluated against the sample, for example a value set that could not be resolved. */
    SKIPPED,
    /** It failed while running, for example an expression that throws on the sample's data. */
    ERROR
}
