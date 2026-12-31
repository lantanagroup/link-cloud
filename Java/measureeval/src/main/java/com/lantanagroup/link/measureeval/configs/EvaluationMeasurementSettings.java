package com.lantanagroup.link.measureeval.configs;

import org.springframework.boot.context.properties.ConfigurationProperties;
import org.springframework.boot.context.properties.bind.DefaultValue;

/**
 * The measurement of time and memory per evaluation. See dev-docs/measureeval-side-by-side.md.
 *
 * @param enabled           records contain patient IDs, so this is for test data only
 * @param runId             written to every record, to tell runs apart
 * @param warmupEvaluations how many evaluations after the start are marked as warm-up
 */
@ConfigurationProperties("link.evaluation-measurement")
public record EvaluationMeasurementSettings(
        @DefaultValue("false") boolean enabled,
        @DefaultValue("") String runId,
        @DefaultValue("0") int warmupEvaluations) {
}
