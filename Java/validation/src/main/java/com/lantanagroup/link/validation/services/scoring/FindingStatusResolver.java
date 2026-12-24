package com.lantanagroup.link.validation.services.scoring;

import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.services.execution.EvaluatedFinding;
import org.springframework.stereotype.Component;

@Component
public class FindingStatusResolver {

    public RubricResultStatus statusOf(EvaluatedFinding finding) {
        // A check that could not be evaluated (e.g. an unresolvable bound value set) is neither a
        // pass nor a failure — it is INCONCLUSIVE and is ignored by score aggregation. This wins over
        // any category decision, so it is checked before the acceptable/severity mapping below.
        if (finding.notEvaluated()) {
            return RubricResultStatus.INCONCLUSIVE;
        }
        Boolean acceptable = finding.acceptable();
        if (Boolean.FALSE.equals(acceptable)) {
            return RubricResultStatus.UNACCEPTABLE;
        }
        if (Boolean.TRUE.equals(acceptable)) {
            // an acceptable error still shows as a warning; anything milder reads as its severity says
            return finding.effectiveSeverity() == Severity.ERROR
                    ? RubricResultStatus.ACCEPTABLE_WITH_WARNINGS
                    : bySeverityAlone(finding.effectiveSeverity());
        }
        return bySeverityAlone(finding.effectiveSeverity());
    }

    /** The mapping without a category decision: an uncategorized error still fails. */
    private RubricResultStatus bySeverityAlone(Severity severity) {
        if (severity == null) {
            return RubricResultStatus.ACCEPTABLE;
        }
        return switch (severity) {
            case ERROR -> RubricResultStatus.UNACCEPTABLE;
            case WARNING -> RubricResultStatus.ACCEPTABLE_WITH_WARNINGS;
            case INFORMATION -> RubricResultStatus.ACCEPTABLE_WITH_INFORMATION;
        };
    }
}
