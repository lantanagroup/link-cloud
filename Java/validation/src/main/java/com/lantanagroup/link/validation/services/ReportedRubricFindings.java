package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.FindingDto;
import com.lantanagroup.link.validation.models.RubricCheckInfo;

import java.util.List;

/**
 * Which rubric findings the pre-qualification OperationOutcome and the stored counts report, so the two always
 * agree: those with a check id whose check emitted ERROR or WARNING. INFORMATION findings, which include those a
 * check could not evaluate, are left out.
 */
public final class ReportedRubricFindings {

    private ReportedRubricFindings() {
    }

    public static boolean isReported(FindingDto finding) {
        Severity severity = emittedSeverity(finding);
        return finding.getCheckId() != null && (severity == Severity.ERROR || severity == Severity.WARNING);
    }

    /**
     * What the check emitted, before any category override moved it. The response field {@code originalSeverity}
     * is only a fallback, as a response setting can leave it out.
     */
    public static Severity emittedSeverity(FindingDto finding) {
        if (finding.getEmittedSeverity() != null) {
            return finding.getEmittedSeverity();
        }
        return finding.getOriginalSeverity() != null ? finding.getOriginalSeverity() : finding.getSeverity();
    }

    /**
     * The check's own severity when it declares one, otherwise the worst that its reported findings carry.
     */
    public static Severity checkSeverity(RubricCheckInfo check, List<FindingDto> findings) {
        if (check != null && check.severity() != null) {
            return check.severity();
        }
        boolean anyError = findings.stream().anyMatch(f -> emittedSeverity(f) == Severity.ERROR);
        return anyError ? Severity.ERROR : Severity.WARNING;
    }

    /**
     * The check's {@code failureMessage}, or null when it has none.
     */
    public static String failureMessage(RubricCheckInfo check) {
        if (check == null || check.failureMessage() == null || check.failureMessage().isBlank()) {
            return null;
        }
        return check.failureMessage();
    }
}
