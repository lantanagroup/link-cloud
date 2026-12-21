package com.lantanagroup.link.validation.services;

import java.util.Locale;
import ca.uhn.fhir.context.FhirContext;
import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.CheckTestOutcome;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.RubricSampleUnavailableException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto.CheckCounts;
import com.lantanagroup.link.validation.models.CheckTestResultDto.CheckResult;
import com.lantanagroup.link.validation.models.CheckTestResultDto.ChildResult;
import com.lantanagroup.link.validation.models.CheckTestResultDto.Finding;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.services.execution.CheckRun;
import com.lantanagroup.link.validation.services.execution.EvaluatedFinding;
import lombok.extern.slf4j.Slf4j;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.springframework.stereotype.Service;

import java.util.ArrayList;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * Tries checks against the sample ({@link RubricSampleService}) without a rubric: the checks are not saved, no result
 * is kept, and nothing is recorded as a dry run.
 *
 * <p>The checks are held to the same rules as the checks of a rubric ({@link RubricDefinitionValidator#validateChecks})
 * and run by the same code as every evaluation ({@link RubricExecutionService#runChecks}), category override
 * included, so a check does here what it would do in a rubric. Each check's outcome comes from the status scoring
 * gives it, except that a check that failed while running is an error.
 *
 * <p>A VALUESET check in combinator mode runs its child checks itself and reports one combined result. To show each
 * child's own result, the children are also run one by one, every child, including those the combined check did
 * not need to run.
 */
@Service
@Slf4j
public class RubricCheckTestService {

    // the codes of the findings a check gets when it fails while running: the one every evaluation gives a check
    // that throws, and the one FhirPathCheckExecutor gives an expression that throws on the data
    private static final Set<String> ERROR_CODES =
            Set.of(RubricExecutionService.CHECK_EXECUTION_ERROR, "fhirpath-evaluation-error");

    private final RubricDefinitionValidator definitionValidator;
    private final RubricExecutionService executionService;
    private final RubricSampleService sampleService;
    private final FhirContext fhirContext;
    private final ObjectMapper objectMapper;

    public RubricCheckTestService(RubricDefinitionValidator definitionValidator,
                                  RubricExecutionService executionService,
                                  RubricSampleService sampleService,
                                  FhirContext fhirContext,
                                  ObjectMapper objectMapper) {
        this.definitionValidator = definitionValidator;
        this.executionService = executionService;
        this.sampleService = sampleService;
        this.fhirContext = fhirContext;
        this.objectMapper = objectMapper;
    }

    /**
     * The check as the executors take it, without its weight. Weight is used only for the numeric score, which a
     * test of checks does not have, so it is cleared here rather than read; that keeps a weight a saved
     * rubric would refuse (2.5, say) from failing a test. Saving, the dry run and real validation still read and
     * check it.
     */
    private RubricCheck toUnscoredCheck(CheckDto check) {
        // a copy without the weight: the caller's check is left as it was sent
        CheckDto unscored = check.toBuilder().weight(null).build();
        return unscored.toCheck(null, writeJson(unscored.getParameters()));
    }

    /**
     * Runs the enabled checks against the sample. A check's {@code weight} is ignored: it only feeds the numeric
     * score, and checks tested on their own are not scored.
     *
     * @throws InvalidRubricDefinitionException when a check breaks a rule; nothing is run then
     * @throws RubricSampleUnavailableException when the sample is not available
     * @throws IllegalStateException when the sample is not FHIR, which is a server problem
     */
    public CheckTestResultDto test(List<CheckDto> checks, String correlationId) {
        definitionValidator.validateChecks(checks);
        long startNanos = System.nanoTime();

        List<RubricCheck> enabled = checks.stream()
                .filter(CheckDto::isEnabled)
                .map(this::toUnscoredCheck)
                .toList();

        List<CheckResult> results = new ArrayList<>(enabled.size());
        if (!enabled.isEmpty()) {
            ExecutionContext ctx = executionService.newContext(sample(), correlationId);
            for (CheckRun run : executionService.runChecks(enabled, ctx)) {
                RubricCheck check = run.check();
                CheckTestOutcome outcome = outcomeOf(run);
                results.add(new CheckResult(check.getCheckLocalId(), check.getType(), check.getDimension(),
                        check.getSeverityOverride(), outcome, noteOf(run, outcome), millis(run), findingsOf(run),
                        children(check, ctx)));
            }
        }

        Map<CheckTestOutcome, Integer> counts = new EnumMap<>(CheckTestOutcome.class);
        results.forEach(r -> counts.merge(r.outcome(), 1, Integer::sum));
        CheckCounts checkCounts = new CheckCounts(checks.size(),
                counts.getOrDefault(CheckTestOutcome.PASS, 0), counts.getOrDefault(CheckTestOutcome.FAIL, 0),
                counts.getOrDefault(CheckTestOutcome.SKIPPED, 0), counts.getOrDefault(CheckTestOutcome.ERROR, 0),
                checks.size() - enabled.size());

        log.info("Tested {} check(s) against the rubric sample (correlation id {}): {} pass, {} fail, {} skipped, "
                        + "{} error, {} disabled, in {} ms",
                checkCounts.total(), LogUtils.sanitize(correlationId), checkCounts.pass(), checkCounts.fail(),
                checkCounts.skipped(), checkCounts.error(), checkCounts.disabled(),
                (System.nanoTime() - startNanos) / 1_000_000);
        return new CheckTestResultDto(correlationId, results, checkCounts);
    }

    // Parsed for each request, as a dry run parses its payload: the executors are handed their own copy to read.
    // A sample that is not available propagates as RubricSampleUnavailableException, which is answered 503, as
    // GET $samples answers for the same condition.
    private IBaseResource sample() {
        String json = sampleService.get().json();
        try {
            return fhirContext.newJsonParser().parseResource(json);
        } catch (RuntimeException e) {
            // the parser's message can quote the sample, which is patient data: only the kind of failure is kept
            throw new IllegalStateException("The rubric sample is not FHIR that can be parsed ("
                    + e.getClass().getSimpleName() + ")");
        }
    }

    /**
     * The result of each child of a VALUESET check in combinator mode, each run on its own; null for any other check.
     */
    private List<ChildResult> children(RubricCheck parent, ExecutionContext ctx) {
        JsonNode childNodes = combinatorChildren(parent);
        if (childNodes == null) {
            return null;
        }
        List<RubricCheck> children = new ArrayList<>(childNodes.size());
        List<String> childIds = new ArrayList<>(childNodes.size());
        for (JsonNode childNode : childNodes) {
            children.add(childCheck(parent, childNode));
            childIds.add(childNode.path("id").asText());
        }
        List<CheckRun> runs = executionService.runChecks(children, ctx);
        List<ChildResult> results = new ArrayList<>(runs.size());
        for (int i = 0; i < runs.size(); i++) {
            CheckRun run = runs.get(i);
            CheckTestOutcome outcome = outcomeOf(run);
            results.add(new ChildResult(childIds.get(i), run.check().getType(), outcome, noteOf(run, outcome),
                    millis(run), findingsOf(run), children(run.check(), ctx)));
        }
        return results;
    }

    // the same test ValueSetCheckExecutor makes to run a check in combinator mode
    private JsonNode combinatorChildren(RubricCheck check) {
        if (check.getType() != CheckType.VALUESET || check.getParametersJson() == null) {
            return null;
        }
        try {
            JsonNode childNodes = objectMapper.readTree(check.getParametersJson()).path("checks");
            return childNodes.isArray() && !childNodes.isEmpty() ? childNodes : null;
        } catch (JsonProcessingException e) {
            return null;
        }
    }

    /**
     * A child as ValueSetCheckExecutor runs it: its id after the parent's, and the parent's dimension and
     * severityOverride unless the child gives its own. The child was checked with the rest of the request, so its
     * type is known.
     */
    private RubricCheck childCheck(RubricCheck parent, JsonNode childNode) {
        String childId = childNode.path("id").asText(null);
        JsonNode parameters = childNode.get("parameters");
        return RubricCheck.builder()
                .checkLocalId(parent.getCheckLocalId() + (childId != null && !childId.isBlank() ? "." + childId : ""))
                .type(CheckType.valueOf(childNode.path("type").asText().trim().toUpperCase(Locale.ROOT)))
                .dimension(enumOr(childNode, "dimension", PiqiDimension.class, parent.getDimension()))
                .severityOverride(enumOr(childNode, "severityOverride", Severity.class, parent.getSeverityOverride()))
                .parametersJson(parameters != null ? writeJson(parameters) : null)
                .enabled(true)
                .build();
    }

    private static <E extends Enum<E>> E enumOr(JsonNode node, String field, Class<E> type, E fallback) {
        if (!node.hasNonNull(field)) {
            return fallback;
        }
        try {
            return Enum.valueOf(type, node.get(field).asText().trim().toUpperCase(Locale.ROOT));
        } catch (IllegalArgumentException e) {
            return fallback;
        }
    }

    /**
     * ERROR when the check failed while running; otherwise from the status scoring gives it: not evaluated is
     * SKIPPED, unacceptable is FAIL, and acceptable, with or without warnings, is PASS.
     */
    static CheckTestOutcome outcomeOf(CheckRun run) {
        if (firstError(run) != null) {
            return CheckTestOutcome.ERROR;
        }
        RubricResultStatus status = run.status();
        if (status == RubricResultStatus.INCONCLUSIVE) {
            return CheckTestOutcome.SKIPPED;
        }
        return status == RubricResultStatus.UNACCEPTABLE ? CheckTestOutcome.FAIL : CheckTestOutcome.PASS;
    }

    // why it errored or could not be evaluated, in the words of the finding that says so
    private static String noteOf(CheckRun run, CheckTestOutcome outcome) {
        return switch (outcome) {
            case ERROR -> firstError(run).raw().getMessage();
            case SKIPPED -> run.findings().isEmpty() ? null : run.findings().get(0).raw().getMessage();
            default -> null;
        };
    }

    private static EvaluatedFinding firstError(CheckRun run) {
        return run.findings().stream()
                .filter(f -> f.raw() != null && ERROR_CODES.contains(f.raw().getCode()))
                .findFirst()
                .orElse(null);
    }

    private static List<Finding> findingsOf(CheckRun run) {
        return run.findings().stream()
                .map(f -> new Finding(f.effectiveSeverity(), f.raw().getCode(), f.raw().getMessage(),
                        f.raw().getLocation(), f.raw().getExpression()))
                .toList();
    }

    private static long millis(CheckRun run) {
        return Math.round(run.durationMs());
    }

    private String writeJson(JsonNode value) {
        if (value == null) {
            return null;
        }
        try {
            return objectMapper.writeValueAsString(value);
        } catch (JsonProcessingException e) {
            // a tree read from the request always writes back out
            throw new IllegalStateException("Could not write check parameters as JSON", e);
        }
    }
}
