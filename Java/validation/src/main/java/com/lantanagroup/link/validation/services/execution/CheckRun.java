package com.lantanagroup.link.validation.services.execution;

import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.RubricResultStatus;

import java.util.List;

/**
 * One check as it ran: its findings after the category override, the status they give the check, and how long it
 * took. A check that threw while running has a {@code check-execution-error} finding, as in every evaluation.
 *
 * @param check      the check that ran
 * @param findings   its findings, after the category override; empty when it found nothing
 * @param status     the check's status from those findings, as scoring sees it
 * @param durationMs how long it ran, in milliseconds
 */
public record CheckRun(RubricCheck check, List<EvaluatedFinding> findings, RubricResultStatus status,
                       double durationMs) {
}
