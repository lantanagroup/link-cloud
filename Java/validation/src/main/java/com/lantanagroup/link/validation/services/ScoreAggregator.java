package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.models.ScoreCardDto;
import com.lantanagroup.link.validation.models.ScoringPolicyDto;
import com.lantanagroup.link.validation.services.execution.CheckExecutionResult;
import com.lantanagroup.link.validation.services.execution.EvaluatedFinding;
import com.lantanagroup.link.validation.services.scoring.FindingStatusResolver;
import com.lantanagroup.link.validation.services.scoring.NumericScoreAggregator;
import lombok.RequiredArgsConstructor;
import org.springframework.stereotype.Component;

import java.util.ArrayList;
import java.util.Collection;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.function.Function;
import java.util.stream.Collectors;


@Component
@RequiredArgsConstructor
public class ScoreAggregator {

    private final FindingStatusResolver statusResolver;
    private final NumericScoreAggregator numericScoreAggregator = new NumericScoreAggregator();

    public ScoreCardDto aggregate(List<CheckExecutionResult> checkResults, ScoringPolicyDto policy) {
        List<CheckExecutionResult> safeCheckResults = checkResults != null ? checkResults : List.of();
        ScoringPolicyDto safePolicy = policy != null ? policy : ScoringPolicyDto.defaultPolicy();
        ScoringPolicyType type = safePolicy.getType() != null
                ? safePolicy.getType()
                : ScoringPolicyType.PIQI_DIMENSION_SCORECARD;

        return switch (type) {
            case PIQI_DIMENSION_SCORECARD -> aggregateDimensionScorecard(safeCheckResults, safePolicy.getRollup());
            case PIQI_CHECK_SCORECARD -> aggregateCheckScorecard(safeCheckResults, safePolicy.getRollup());
            case PIQI_PASS_FAIL -> aggregatePassFail(safeCheckResults);
            case PIQI_NUMERIC_CHECK_SCORECARD, PIQI_NUMERIC_DIMENSION_SCORECARD ->
                    numericScoreAggregator.aggregate(safeCheckResults, safePolicy);
        };
    }


    private ScoreCardDto aggregateDimensionScorecard(List<CheckExecutionResult> checkResults, RollupStrategy rollup) {
        // Seeded only from dimensions that actually have an executed rubric check, not from every
        // PiqiDimension value. A dimension the rubric never checks (or one whose checks were all
        // disabled/skipped) is simply absent from the scorecard rather than reading as a silent
        // ACCEPTABLE. This needs no declared-dimensions metadata from the version — it derives the
        // scored dimensions from the checks that ran.
        Map<PiqiDimension, List<RubricResultStatus>> checksByDim = new EnumMap<>(PiqiDimension.class);
        for (CheckExecutionResult result : checkResults) {
            PiqiDimension dimension = result.getDimension();
            if (dimension == null) {
                continue;
            }
            checksByDim.computeIfAbsent(dimension, d -> new ArrayList<>()).add(result.getStatus());
        }
        // The rubric's roll-up is used at both levels: checks into a dimension, then dimensions into the overall.
        Map<PiqiDimension, RubricResultStatus> byDim = new EnumMap<>(PiqiDimension.class);
        checksByDim.forEach((dimension, statuses) -> byDim.put(dimension, rollUp(statuses, rollup)));
        return ScoreCardDto.builder()
                .interpretation(rollUp(byDim.values(), rollup))
                .byDimension(byDim)
                .build();
    }


    private ScoreCardDto aggregateCheckScorecard(List<CheckExecutionResult> checkResults, RollupStrategy rollup) {
        Map<String, RubricResultStatus> byCheck = new LinkedHashMap<>();
        for (CheckExecutionResult result : checkResults) {
            byCheck.put(result.getCheckLocalId(), result.getStatus());
        }
        return ScoreCardDto.builder()
                .interpretation(rollUp(byCheck.values(), rollup))
                .byCheck(byCheck)
                .build();
    }

    /**
     * Collapse a single check's findings into one status (used to build per-check results).
     * Findings arrive post category override, so an "acceptable" error no longer fails its check
     * while an uncategorized error still does — see {@link FindingStatusResolver}.
     */
    public RubricResultStatus collapseCheckStatus(List<EvaluatedFinding> findings) {
        if (findings == null || findings.isEmpty()) {
            return RubricResultStatus.ACCEPTABLE;
        }
        // Seed with the neutral INCONCLUSIVE: worse() treats it as absent, so a check whose findings
        // are all "not evaluated" stays INCONCLUSIVE, while any conclusive finding overrides it.
        RubricResultStatus status = RubricResultStatus.INCONCLUSIVE;
        for (EvaluatedFinding f : findings) {
            status = worse(status, statusResolver.statusOf(f));
        }
        return status;
    }

    /**
     * Check-based pass/fail: any single failing check fails the whole result; otherwise it passes.
     * scoringPolicy.rollup has no effect here by design — WORST_OF/BEST_OF/MAJORITY/ALL_MUST_PASS
     * are PIQI_CHECK_SCORECARD concepts.
     */
    private ScoreCardDto aggregatePassFail(List<CheckExecutionResult> checkResults) {
        // Not-evaluated checks are ignored; the result is INCONCLUSIVE only if every check was.
        List<RubricResultStatus> conclusive = checkResults.stream()
                .map(CheckExecutionResult::getStatus)
                .filter(s -> s != RubricResultStatus.INCONCLUSIVE)
                .toList();
        RubricResultStatus interpretation;
        if (conclusive.isEmpty()) {
            interpretation = checkResults.isEmpty()
                    ? RubricResultStatus.ACCEPTABLE
                    : RubricResultStatus.INCONCLUSIVE;
        } else {
            boolean anyFailed = conclusive.stream()
                    .anyMatch(s -> binarize(s) == RubricResultStatus.UNACCEPTABLE);
            interpretation = anyFailed ? RubricResultStatus.UNACCEPTABLE : RubricResultStatus.ACCEPTABLE;
        }
        return ScoreCardDto.builder().interpretation(interpretation).build();
    }

    /**
     * Keeps whichever of two statuses is worse (higher severity rank), with INCONCLUSIVE treated as
     * neutral: a conclusive status always wins, and only two INCONCLUSIVE inputs stay INCONCLUSIVE.
     * This is what lets "not evaluated" checks be ignored by aggregation rather than dominating it.
     */
    private RubricResultStatus worse(RubricResultStatus current, RubricResultStatus candidate) {
        if (current == RubricResultStatus.INCONCLUSIVE) {
            return candidate;
        }
        if (candidate == RubricResultStatus.INCONCLUSIVE) {
            return current;
        }
        return severityRank(candidate) > severityRank(current) ? candidate : current;
    }

    private RubricResultStatus rollUp(Collection<RubricResultStatus> statuses, RollupStrategy rollup) {
        // INCONCLUSIVE ("not evaluated") entries are excluded from the roll-up so they neither pass
        // nor fail the overall. Only when nothing conclusive remains does the overall become
        // INCONCLUSIVE; an empty scorecard stays ACCEPTABLE.
        List<RubricResultStatus> conclusive = statuses.stream()
                .filter(s -> s != RubricResultStatus.INCONCLUSIVE)
                .toList();
        if (conclusive.isEmpty()) {
            return statuses.isEmpty() ? RubricResultStatus.ACCEPTABLE : RubricResultStatus.INCONCLUSIVE;
        }
        RollupStrategy strategy = rollup != null ? rollup : RollupStrategy.WORST_OF;
        return switch (strategy) {
            // ALL_MUST_PASS is a documented alias of WORST_OF, not a stricter variant: "every entry
            // must pass" and "the overall status is the worst status present" are the same rule once
            // a warning is not treated as a failure. It is retained rather than removed because it
            // is a persisted value in rubric_version.scoring_policy_json.
            case WORST_OF, ALL_MUST_PASS -> worstOf(conclusive);
            case BEST_OF -> bestOf(conclusive);
            case PASS_FAIL -> passFail(conclusive);
            case MAJORITY -> majority(conclusive);
        };
    }

    /** Overall status equals the worst status present across all entries. */
    private RubricResultStatus worstOf(Collection<RubricResultStatus> statuses) {
        return statuses.stream()
                .max(Comparator.comparingInt(ScoreAggregator::severityRank))
                .orElse(RubricResultStatus.ACCEPTABLE);
    }

    private RubricResultStatus bestOf(Collection<RubricResultStatus> statuses) {
        return statuses.stream()
                .min(Comparator.comparingInt(ScoreAggregator::severityRank))
                .orElse(RubricResultStatus.ACCEPTABLE);
    }

    private RubricResultStatus passFail(Collection<RubricResultStatus> statuses) {
        return binarize(worstOf(statuses));
    }

    private static RubricResultStatus binarize(RubricResultStatus status) {
        return severityRank(status) >= severityRank(RubricResultStatus.UNACCEPTABLE)
                ? RubricResultStatus.UNACCEPTABLE
                : RubricResultStatus.ACCEPTABLE;
    }

    private RubricResultStatus majority(Collection<RubricResultStatus> statuses) {
        // ACCEPTABLE and ACCEPTABLE_WITH_INFORMATION are both clean passes, so they count together. Counted apart
        // they would split the vote and let a smaller number of failures win.
        boolean anyInformation = statuses.contains(RubricResultStatus.ACCEPTABLE_WITH_INFORMATION);
        Map<RubricResultStatus, Long> counts = statuses.stream()
                .map(s -> s == RubricResultStatus.ACCEPTABLE_WITH_INFORMATION ? RubricResultStatus.ACCEPTABLE : s)
                .collect(Collectors.groupingBy(Function.identity(), Collectors.counting()));
        RubricResultStatus winner = counts.entrySet().stream()
                .max(Comparator.<Map.Entry<RubricResultStatus, Long>>comparingLong(Map.Entry::getValue)
                        .thenComparingInt(e -> severityRank(e.getKey())))
                .map(Map.Entry::getKey)
                .orElse(RubricResultStatus.ACCEPTABLE);
        return winner == RubricResultStatus.ACCEPTABLE && anyInformation
                ? RubricResultStatus.ACCEPTABLE_WITH_INFORMATION
                : winner;
    }

    private static int severityRank(RubricResultStatus status) {
        return switch (status) {
            // INCONCLUSIVE is filtered out (rollUp) or handled as neutral (worse) before ranking; the
            // floor value is defensive so it can never outrank a conclusive status if one slips through.
            case INCONCLUSIVE -> -1;
            case ACCEPTABLE -> 0;
            case ACCEPTABLE_WITH_INFORMATION -> 1;
            case ACCEPTABLE_WITH_WARNINGS -> 2;
            case UNACCEPTABLE -> 3;
        };
    }
}
