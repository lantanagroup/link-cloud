package com.lantanagroup.link.validation.configs;

import lombok.Getter;
import lombok.Setter;
import org.springframework.boot.context.properties.ConfigurationProperties;
import org.springframework.context.annotation.Configuration;

/**
 * Flags controlling the pre-qualification OperationOutcome that the Validation service writes to the
 * patient NDJSON. Validation is the sole writer of that resource (LEGLINK-425).
 */
@Getter
@Setter
@Configuration
@ConfigurationProperties("pre-qualification")
public class PreQualificationConfig {
    /**
     * Master gate. When true, Validation writes the pre-qualification OperationOutcome to the
     * patient NDJSON. When false (default), it writes nothing.
     */
    private boolean writePreQualOperationOutcome = false;

    /**
     * When false, the {@code expression[]} of each issue is omitted from the OperationOutcome.
     */
    private boolean writeExpressionsInOperationOutcome = true;

    /**
     * When false, an OperationOutcome built from rubric engine findings has no {@code issue.details}. When true, each
     * issue's {@code details.text} is its check's {@code failureMessage}. The legacy validator's issues are unaffected.
     */
    private boolean writeRubricDetailsInOperationOutcome = true;
}
