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
 * Scores the numeric policy types (piqi-numeric-check-scorecard, piqi-numeric-dimension-scorecard) from the
 * check statuses that are already computed. It doesn't change findings or statuses.
 *
 * <pre>
 * credit = 1 ACCEPTABLE, warningCredit ACCEPTABLE_WITH_WARNINGS, 0 UNACCEPTABLE
 * score  = sum(weight x credit) / sum(weight) x 100, HALF_UP to 2 decimals
 * </pre>
 *
 * INCONCLUSIVE checks are left out of both sums, and so are checks whose executor threw
 * (check-execution-error). The other policy types still count those as UNACCEPTABLE.
 */
public class NumericScoreAggregator {
    private static final Logger logger = LoggerFactory.getLogger(NumericScoreAggregator.class);

    public static final BigDecimal DEFAULT_ACCEPTABLE = BigDecimal.valueOf(90);
    public static final BigDecimal DEFAULT_ACCEPTABLE_WITH_WARNINGS = BigDecimal.valueOf(70);
    public static final BigDecimal DEFAULT_WARNING_CREDIT = new BigDecimal("0.5");

    private static final BigDecimal HUNDRED = BigDecimal.valueOf(100);

    public ScoreCardDto aggregate(List<CheckExecutionResult> checkResults, ScoringPolicyDto policy) {
        BigDecimal warningCredit = orDefault(policy.getWarningCredit(), DEFAULT_WARNING_CREDIT);

        List<Scored> scored = checkResults.stream().map(r -> score(r, warningCredit)).toList();
        BigDecimal total = BigDecimal.ZERO;
        BigDecimal earned = BigDecimal.ZERO;
        for (Scored s : scored) {
            if (s.counted()) {
                total = total.add(BigDecimal.valueOf(s.weight()));
                earned = earned.add(s.earned());
            }
        }

        BigDecimal value = null;
        RubricResultStatus interpretation;
        if (total.signum() == 0) {
            // nothing to score: ACCEPTABLE if there were no enabled checks (same as the other types),
            // otherwise INCONCLUSIVE. value stays null rather than 0
            interpretation = checkResults.isEmpty() ? RubricResultStatus.ACCEPTABLE : RubricResultStatus.INCONCLUSIVE;
        } else {
            value = earned.multiply(HUNDRED).divide(total, 2, RoundingMode.HALF_UP);
            interpretation = statusOf(value, policy);
        }

        ScoreCardDto.ScoreCardDtoBuilder card = ScoreCardDto.builder()
                .interpretation(interpretation)
                .value(value);
        if (policy.getType() == ScoringPolicyType.PIQI_NUMERIC_DIMENSION_SCORECARD) {
            groupByDimension(scored, card);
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
                    .earned(s.counted() ? display(s.earned()) : null)
                    .build());
        }
        breakdown.sort(byLossThen(ScoreBreakdownEntryDto::getCheckId));
        card.byCheck(byCheck).breakdown(breakdown);
    }

    private void groupByDimension(List<Scored> scored, ScoreCardDto.ScoreCardDtoBuilder card) {
        // only dimensions that have an enabled check, same as piqi-dimension-scorecard
        Map<PiqiDimension, RubricResultStatus> byDimension = new EnumMap<>(PiqiDimension.class);
        Map<PiqiDimension, Integer> weightByDimension = new EnumMap<>(PiqiDimension.class);
        Map<PiqiDimension, BigDecimal> earnedByDimension = new EnumMap<>(PiqiDimension.class);
        for (Scored s : scored) {
            if (s.dimension() == null) {
                // RubricDefinitionValidator refuses a check without a dimension, so only a row saved around it gets
                // here. It still counts toward the total but has no breakdown row: say so instead of hiding it.
                logger.warn("Check {} has no dimension; it counts toward the total score but appears in no "
                        + "dimension breakdown", LogUtils.sanitize(s.checkId()));
                continue;
            }
            byDimension.merge(s.dimension(), s.status(), NumericScoreAggregator::worse);
            if (s.counted()) {
                weightByDimension.merge(s.dimension(), s.weight(), Integer::sum);
                earnedByDimension.merge(s.dimension(), s.earned(), BigDecimal::add);
            }
        }
        List<ScoreBreakdownEntryDto> breakdown = new ArrayList<>(byDimension.size());
        byDimension.forEach((dimension, status) -> {
            BigDecimal earned = earnedByDimension.get(dimension);
            breakdown.add(ScoreBreakdownEntryDto.builder()
                    .dimension(dimension)
                    .weight(weightByDimension.get(dimension))
                    .status(status)
                    .earned(earned != null ? display(earned) : null)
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
            case ACCEPTABLE -> BigDecimal.ONE;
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
        if (value.compareTo(orDefault(policy.getAcceptableWithWarningsThreshold(), DEFAULT_ACCEPTABLE_WITH_WARNINGS)) >= 0) {
            return RubricResultStatus.ACCEPTABLE_WITH_WARNINGS;
        }
        return RubricResultStatus.UNACCEPTABLE;
    }

    // biggest loss (weight - earned) first, then by id, INCONCLUSIVE rows last
    private static Comparator<ScoreBreakdownEntryDto> byLossThen(java.util.function.Function<ScoreBreakdownEntryDto, String> id) {
        return Comparator.<ScoreBreakdownEntryDto>comparingInt(e -> e.getEarned() == null ? 1 : 0)
                .thenComparing(e -> e.getEarned() == null
                        ? BigDecimal.ZERO
                        : BigDecimal.valueOf(e.getWeight()).subtract(e.getEarned()), Comparator.reverseOrder())
                .thenComparing(id);
    }

    // worst status wins, INCONCLUSIVE ignored (same as the dimension scorecard)
    private static RubricResultStatus worse(RubricResultStatus current, RubricResultStatus candidate) {
        if (current == RubricResultStatus.INCONCLUSIVE) {
            return candidate;
        }
        if (candidate == RubricResultStatus.INCONCLUSIVE) {
            return current;
        }
        return rank(candidate) > rank(current) ? candidate : current;
    }

    private static int rank(RubricResultStatus status) {
        return switch (status) {
            case INCONCLUSIVE -> -1;
            case ACCEPTABLE -> 0;
            case ACCEPTABLE_WITH_WARNINGS -> 1;
            case UNACCEPTABLE -> 2;
        };
    }

    // keep at least one decimal so earned reads as points (2.0, 0.5, 0.25)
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
}
