package com.lantanagroup.link.validation.services.scoring;

import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.models.ScoreBreakdownEntryDto;
import com.lantanagroup.link.validation.models.ScoreCardDto;
import com.lantanagroup.link.validation.models.ScoringPolicyDto;
import com.lantanagroup.link.validation.services.execution.CheckExecutionResult;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

import java.math.BigDecimal;
import java.math.RoundingMode;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Scores the numeric policy types (piqi-check-score, piqi-dimension-score) from the
 * check statuses that are already computed. It doesn't change findings or statuses.
 *
 * <pre>
 * credit = 1 ACCEPTABLE and ACCEPTABLE_WITH_INFORMATION, warningCredit ACCEPTABLE_WITH_WARNINGS, 0 UNACCEPTABLE
 * score  = sum(weight x credit) / sum(weight) x 100, HALF_UP to 2 decimals
 * </pre>
 *
 * The same thresholds turn a score into a status for the overall result and for each dimension. The overall score
 * is always taken over all checks, not over the dimension scores.
 * <p>
 * INCONCLUSIVE checks are left out of both sums, and so are checks whose executor threw
 * (check-execution-error). The other policy types still count those as UNACCEPTABLE.
 */
public class NumericScoreAggregator {
    private static final Logger logger = LoggerFactory.getLogger(NumericScoreAggregator.class);

    public static final BigDecimal DEFAULT_ACCEPTABLE = BigDecimal.valueOf(90);
    public static final BigDecimal DEFAULT_ACCEPTABLE_WITH_WARNINGS = BigDecimal.valueOf(70);
    public static final BigDecimal DEFAULT_WARNING_CREDIT = new BigDecimal("0.5");
    // the weight of a check that gives none
    public static final int DEFAULT_WEIGHT = 1;

    private static final BigDecimal HUNDRED = BigDecimal.valueOf(100);

    public ScoreCardDto aggregate(List<CheckExecutionResult> checkResults, ScoringPolicyDto policy) {
        BigDecimal warningCredit = orDefault(policy.getWarningCredit(), DEFAULT_WARNING_CREDIT);

        List<Scored> scored = checkResults.stream().map(r -> score(r, warningCredit)).toList();
        Tally overall = new Tally();
        scored.forEach(overall::add);

        // nothing to score: ACCEPTABLE if there were no enabled checks (same as the other types),
        // otherwise INCONCLUSIVE. The totals and percentage stay null rather than 0
        RubricResultStatus interpretation = checkResults.isEmpty()
                ? RubricResultStatus.ACCEPTABLE
                : overall.status(policy);

        ScoreCardDto.ScoreCardDtoBuilder card = ScoreCardDto.builder()
                .interpretation(interpretation)
                .totalWeight(overall.counted() ? overall.weight : null)
                .totalEarnedWeight(overall.counted() ? display(overall.earned) : null)
                .valueInPercentage(overall.score());
        if (policy.getType() == ScoringPolicyType.PIQI_NUMERIC_DIMENSION_SCORECARD) {
            groupByDimension(scored, policy, card);
        } else {
            groupByCheck(scored, card);
        }
        return card.build();
    }

    private void groupByCheck(List<Scored> scored, ScoreCardDto.ScoreCardDtoBuilder card) {
        Map<String, RubricResultStatus> byCheck = new LinkedHashMap<>();
        List<ScoreBreakdownEntryDto> breakdown = new ArrayList<>(scored.size());
        for (Scored s : scored) {
            byCheck.put(s.checkId(), s.status());
            breakdown.add(ScoreBreakdownEntryDto.builder()
                    .checkId(s.checkId())
                    .weight(s.weight())
                    .status(s.status())
                    .earnedWeight(s.counted() ? display(s.earned()) : null)
                    .build());
        }
        breakdown.sort(byLossThen(ScoreBreakdownEntryDto::getCheckId));
        card.byCheck(byCheck).breakdown(breakdown);
    }

    private void groupByDimension(List<Scored> scored, ScoringPolicyDto policy, ScoreCardDto.ScoreCardDtoBuilder card) {
        // only dimensions that have an enabled check, same as piqi-dimension-status
        Map<PiqiDimension, Tally> tallies = new EnumMap<>(PiqiDimension.class);
        for (Scored s : scored) {
            if (s.dimension() == null) {
                // RubricDefinitionValidator refuses a check without a dimension, so only a row saved around it gets
                // here. It still counts toward the total but has no breakdown row: say so instead of hiding it.
                logger.warn("Check {} has no dimension; it counts toward the total score but appears in no "
                        + "dimension breakdown", LogUtils.sanitize(s.checkId()));
                continue;
            }
            tallies.computeIfAbsent(s.dimension(), d -> new Tally()).add(s);
        }
        Map<PiqiDimension, RubricResultStatus> byDimension = new EnumMap<>(PiqiDimension.class);
        List<ScoreBreakdownEntryDto> breakdown = new ArrayList<>(tallies.size());
        tallies.forEach((dimension, tally) -> {
            RubricResultStatus status = tally.status(policy);
            byDimension.put(dimension, status);
            breakdown.add(ScoreBreakdownEntryDto.builder()
                    .dimension(dimension)
                    .weight(tally.counted() ? tally.weight : null)
                    .status(status)
                    .earnedWeight(tally.counted() ? display(tally.earned) : null)
                    .build());
        });
        breakdown.sort(byLossThen(e -> e.getDimension().name()));
        card.byDimension(byDimension).breakdown(breakdown);
    }

    private static Scored score(CheckExecutionResult r, BigDecimal warningCredit) {
        // executor threw: show as INCONCLUSIVE and leave it out of the score
        RubricResultStatus status = r.isExecutionError() || r.getStatus() == null
                ? RubricResultStatus.INCONCLUSIVE
                : r.getStatus();
        BigDecimal credit = switch (status) {
            case ACCEPTABLE, ACCEPTABLE_WITH_INFORMATION -> BigDecimal.ONE;
            case ACCEPTABLE_WITH_WARNINGS -> warningCredit;
            case UNACCEPTABLE -> BigDecimal.ZERO;
            case INCONCLUSIVE -> null;
        };
        BigDecimal earned = credit == null ? null : BigDecimal.valueOf(r.getWeight()).multiply(credit);
        return new Scored(r.getCheckLocalId(), r.getDimension(), r.getWeight(), status, earned);
    }

    // compare the rounded score so the status matches the number shown (89.996 -> 90.00 -> ACCEPTABLE)
    private static RubricResultStatus statusOf(BigDecimal value, ScoringPolicyDto policy) {
        if (value.compareTo(orDefault(policy.getAcceptableThreshold(), DEFAULT_ACCEPTABLE)) >= 0) {
            return RubricResultStatus.ACCEPTABLE;
        }
        if (value.compareTo(orDefault(
                policy.getAcceptableWithWarningsThreshold(), DEFAULT_ACCEPTABLE_WITH_WARNINGS)) >= 0) {
            return RubricResultStatus.ACCEPTABLE_WITH_WARNINGS;
        }
        return RubricResultStatus.UNACCEPTABLE;
    }

    // biggest loss (weight - earnedWeight) first, then by id, INCONCLUSIVE rows last
    private static Comparator<ScoreBreakdownEntryDto> byLossThen(
            java.util.function.Function<ScoreBreakdownEntryDto, String> id) {
        return Comparator.<ScoreBreakdownEntryDto>comparingInt(e -> e.getEarnedWeight() == null ? 1 : 0)
                .thenComparing(e -> e.getEarnedWeight() == null
                        ? BigDecimal.ZERO
                        : BigDecimal.valueOf(e.getWeight()).subtract(e.getEarnedWeight()), Comparator.reverseOrder())
                .thenComparing(id);
    }

    // keep at least one decimal so an earned weight reads as points (2.0, 0.5, 0.25)
    private static BigDecimal display(BigDecimal earned) {
        BigDecimal stripped = earned.stripTrailingZeros();
        return stripped.scale() < 1 ? stripped.setScale(1) : stripped;
    }

    private static BigDecimal orDefault(BigDecimal value, BigDecimal fallback) {
        return value != null ? value : fallback;
    }

    private record Scored(String checkId, PiqiDimension dimension, int weight,
                          RubricResultStatus status, BigDecimal earned) {
        boolean counted() {
            return earned != null;
        }
    }

    /** Points of a group of checks: one dimension, or the whole rubric. Checks that don't count are skipped. */
    private static final class Tally {
        private int weight;
        private BigDecimal earned = BigDecimal.ZERO;
        private boolean anyInformation;

        void add(Scored s) {
            if (!s.counted()) {
                return;
            }
            weight += s.weight();
            earned = earned.add(s.earned());
            anyInformation |= s.status() == RubricResultStatus.ACCEPTABLE_WITH_INFORMATION;
        }

        boolean counted() {
            return weight > 0;
        }

        BigDecimal score() {
            return counted()
                    ? earned.multiply(HUNDRED).divide(BigDecimal.valueOf(weight), 2, RoundingMode.HALF_UP)
                    : null;
        }

        RubricResultStatus status(ScoringPolicyDto policy) {
            if (!counted()) {
                return RubricResultStatus.INCONCLUSIVE;
            }
            RubricResultStatus status = statusOf(score(), policy);
            // an ACCEPTABLE score still says when one of its checks has something to read
            return status == RubricResultStatus.ACCEPTABLE && anyInformation
                    ? RubricResultStatus.ACCEPTABLE_WITH_INFORMATION
                    : status;
        }
    }
}
