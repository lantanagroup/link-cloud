package com.lantanagroup.link.validation.services;

import java.util.Locale;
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
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.RubricSampleUnavailableException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto.CheckCounts;
import com.lantanagroup.link.validation.models.CheckTestResultDto.CheckResult;
import com.lantanagroup.link.validation.models.CheckTestResultDto.ChildResult;
import com.lantanagroup.link.validation.models.CheckTestResultDto.Finding;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.ScoringPolicyDto;
import com.lantanagroup.link.validation.services.execution.CheckRun;
import com.lantanagroup.link.validation.services.execution.EvaluatedFinding;
import com.lantanagroup.link.validation.services.execution.TestChecksRoutingExecutor;
import com.lantanagroup.link.validation.exceptions.RubricCheckTestBusyException;
import jakarta.annotation.PreDestroy;
import lombok.extern.slf4j.Slf4j;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.Resource;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Service;

import java.util.ArrayList;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.Future;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.SynchronousQueue;
import java.util.concurrent.ThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Tries checks without a rubric against a FHIR resource the caller sends or, when it sends none, against the sample
 * ({@link RubricSampleService}); {@link CheckTestInputReader} reads either. The checks are not saved, no result is
 * kept, and nothing is recorded as a dry run.
 *
 * <p>The checks are held to the same rules as the checks of a rubric ({@link RubricDefinitionValidator#validateChecks})
 * and run by the same code as every evaluation ({@link RubricExecutionService#runChecks}), category override
 * included, so a check does here what it would do in a rubric. The checks that ran are then scored with the scoring
 * policy sent, as an evaluation scores a rubric's ({@link ResultEnvelopeAssembler#score}). Each check's outcome comes
 * from the status scoring gives it, except that a check that failed while running is an error.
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

    public static final int DEFAULT_MAX_CONCURRENT = 2;
    public static final long DEFAULT_TIMEOUT_SECONDS = 60;

    private final RubricDefinitionValidator definitionValidator;
    private final RubricExecutionService executionService;
    private final RubricSampleService sampleService;
    private final CheckTestInputReader inputReader;
    private final ResultEnvelopeAssembler envelopeAssembler;
    private final ObjectMapper objectMapper;
    // Tests of checks run here and nowhere else: never on the request thread, never on the check pool the Kafka
    // pipeline uses. Its threads are marked, so the work a check spreads over more threads stays off the pipeline's
    // pools too (TestChecksRoutingExecutor). No queue: when every thread is busy a test is refused at once (503)
    // rather than waiting.
    private final ThreadPoolExecutor testPool;
    private final long timeoutSeconds;

    // the sample parsed once; each test runs against its own copy (see sample())
    private volatile ParsedSample parsed;

    private record ParsedSample(String sha256, IBaseResource resource) {
    }

    public RubricCheckTestService(RubricDefinitionValidator definitionValidator,
                                  RubricExecutionService executionService,
                                  RubricSampleService sampleService,
                                  CheckTestInputReader inputReader,
                                  ResultEnvelopeAssembler envelopeAssembler,
                                  ObjectMapper objectMapper) {
        this(definitionValidator, executionService, sampleService, inputReader, envelopeAssembler, objectMapper,
                DEFAULT_MAX_CONCURRENT, DEFAULT_TIMEOUT_SECONDS);
    }

    @Autowired
    public RubricCheckTestService(RubricDefinitionValidator definitionValidator,
                                  RubricExecutionService executionService,
                                  RubricSampleService sampleService,
                                  CheckTestInputReader inputReader,
                                  ResultEnvelopeAssembler envelopeAssembler,
                                  ObjectMapper objectMapper,
                                  @Value("${link.rubric.test-checks.max-concurrent:" + DEFAULT_MAX_CONCURRENT + "}")
                                  int maxConcurrent,
                                  @Value("${link.rubric.test-checks.timeout-seconds:" + DEFAULT_TIMEOUT_SECONDS + "}")
                                  long timeoutSeconds) {
        this.definitionValidator = definitionValidator;
        this.executionService = executionService;
        this.sampleService = sampleService;
        this.inputReader = inputReader;
        this.envelopeAssembler = envelopeAssembler;
        this.objectMapper = objectMapper;
        if (maxConcurrent < 1) {
            throw new IllegalArgumentException("link.rubric.test-checks.max-concurrent must be at least 1");
        }
        if (timeoutSeconds < 1) {
            throw new IllegalArgumentException("link.rubric.test-checks.timeout-seconds must be at least 1");
        }
        this.timeoutSeconds = timeoutSeconds;
        AtomicInteger threadNumber = new AtomicInteger();
        this.testPool = new ThreadPoolExecutor(maxConcurrent, maxConcurrent, 0L, TimeUnit.MILLISECONDS,
                new SynchronousQueue<>(), runnable -> {
                    Thread thread = new Thread(() -> {
                        TestChecksRoutingExecutor.markTestChecksThread();
                        runnable.run();
                    }, "rubric-test-checks-" + threadNumber.incrementAndGet());
                    thread.setDaemon(true);
                    return thread;
                }, new ThreadPoolExecutor.AbortPolicy());
    }

    @PreDestroy
    void shutdown() {
        testPool.shutdownNow();
    }

    /** The check as the executors take it, weight included: numeric scoring reads it. */
    private RubricCheck toCheck(CheckDto check) {
        return check.toCheck(null, writeJson(check.getParameters()));
    }

    /**
     * Runs the enabled checks against the resource sent or, when none is sent, the sample, and scores them with the
     * scoring policy, as a dry run scores a rubric.
     *
     * @param scoringPolicy the policy to score with, as a rubric definition gives it; held to a save's rules, and
     *                      the checks' weights with it
     * @param bundle the text of a JSON or YAML file holding the FHIR resource to test against; null to use the
     *               sample. Read on the test's own thread, within its time limit, even when no check is enabled.
     * @throws InvalidRubricDefinitionException when a check, the policy or a weight breaks a rule; nothing is run then
     * @throws InvalidRubricRequestException    when the resource sent cannot be used; nothing is run then
     * @throws RubricSampleUnavailableException when no resource is sent and the sample is not available
     * @throws RubricCheckTestBusyException when as many tests as are allowed at once are running, or this one did
     *                                      not finish within link.rubric.test-checks.timeout-seconds
     * @throws IllegalStateException when the sample is not FHIR, which is a server problem
     */
    public CheckTestResultDto test(List<CheckDto> checks, JsonNode scoringPolicy, String bundle, String correlationId) {
        // refused before taking a thread: a request that breaks a rule is a 400 even when the service is busy
        definitionValidator.validateChecks(checks, scoringPolicy);
        Future<CheckTestResultDto> future;
        try {
            future = testPool.submit(() -> run(checks, scoringPolicy, bundle, correlationId));
        } catch (RejectedExecutionException e) {
            throw new RubricCheckTestBusyException("As many tests of checks as the service runs at once are "
                    + "running; try again shortly");
        }
        try {
            return future.get(timeoutSeconds, TimeUnit.SECONDS);
        } catch (TimeoutException e) {
            // an executor may not stop when interrupted; its thread stays taken until it ends, so the limit holds
            future.cancel(true);
            throw new RubricCheckTestBusyException("The test of checks did not finish within " + timeoutSeconds
                    + " seconds");
        } catch (InterruptedException e) {
            future.cancel(true);
            Thread.currentThread().interrupt();
            throw new RubricCheckTestBusyException("The test of checks was interrupted");
        } catch (ExecutionException e) {
            if (e.getCause() instanceof RuntimeException runtime) {
                throw runtime;
            }
            if (e.getCause() instanceof Error error) {
                throw error;
            }
            throw new IllegalStateException("The test of checks failed", e.getCause());
        }
    }

    private CheckTestResultDto run(List<CheckDto> checks, JsonNode scoringPolicy, String bundle, String correlationId) {
        long startNanos = System.nanoTime();
        // read even when no check is enabled, so a file that cannot be used is always reported
        IBaseResource sent = bundle != null ? inputReader.readSent(bundle) : null;

        List<RubricCheck> enabled = checks.stream()
                .filter(CheckDto::isEnabled)
                .map(this::toCheck)
                .toList();

        List<CheckResult> results = new ArrayList<>(enabled.size());
        // nothing ran, nothing to score: left out rather than the ACCEPTABLE an empty scorecard reads as
        ResultEnvelopeAssembler.Scored scored = null;
        if (!enabled.isEmpty()) {
            ExecutionContext ctx = executionService.newContext(sent != null ? sent : sample(), correlationId);
            List<CheckRun> runs = executionService.runChecksSequentially(enabled, ctx);
            for (CheckRun run : runs) {
                RubricCheck check = run.check();
                CheckTestOutcome outcome = outcomeOf(run);
                results.add(new CheckResult(check.getCheckLocalId(), check.getType(), check.getDimension(),
                        check.getSeverityOverride(), outcome, noteOf(run, outcome), millis(run), findingsOf(run),
                        children(check, ctx)));
            }
            // scored from the top-level runs only: a combinator's children are shown, not scored, as in a rubric
            RubricExecutionService.CollectedRuns collected = RubricExecutionService.collect(runs);
            scored = envelopeAssembler.score(ScoringPolicyDto.from(scoringPolicy), collected.findings(),
                    collected.checkResults());
        }

        Map<CheckTestOutcome, Integer> counts = new EnumMap<>(CheckTestOutcome.class);
        results.forEach(r -> counts.merge(r.outcome(), 1, Integer::sum));
        CheckCounts checkCounts = new CheckCounts(checks.size(),
                counts.getOrDefault(CheckTestOutcome.PASS, 0), counts.getOrDefault(CheckTestOutcome.FAIL, 0),
                counts.getOrDefault(CheckTestOutcome.SKIPPED, 0), counts.getOrDefault(CheckTestOutcome.ERROR, 0),
                checks.size() - enabled.size());

        log.info("Tested {} check(s) against {} (correlation id {}): {} pass, {} fail, {} skipped, "
                        + "{} error, {} disabled, in {} ms; scored {}",
                checkCounts.total(), sent != null ? "the resource sent" : "the rubric sample",
                LogUtils.sanitize(correlationId), checkCounts.pass(), checkCounts.fail(),
                checkCounts.skipped(), checkCounts.error(), checkCounts.disabled(),
                (System.nanoTime() - startNanos) / 1_000_000,
                scored != null ? scored.score().getInterpretation() : "nothing, no check ran");
        if (scored == null) {
            return new CheckTestResultDto(correlationId, null, null, null, null, null, results, checkCounts);
        }
        return new CheckTestResultDto(correlationId, scored.score().getInterpretation(), scored.policy().getType(),
                scored.rollup(), scored.score(), scored.summary(), results, checkCounts);
    }

    // Parsed once (the sample does not change after startup; its hash is checked in case it ever does), and each
    // test is handed its own deep copy: much cheaper than parsing the JSON again, and whatever an executor does to
    // its resource (HAPI getters create missing elements) cannot reach another test.
    // A sample that is not available propagates as RubricSampleUnavailableException, which is answered 503, as
    // GET $samples answers for the same condition.
    private IBaseResource sample() {
        RubricSampleService.Sample sample = sampleService.get();
        ParsedSample current = parsed;
        if (current == null || !current.sha256().equals(sample.sha256())) {
            current = new ParsedSample(sample.sha256(), inputReader.readSample(sample.json()));
            parsed = current;
        }
        if (current.resource() instanceof Resource resource) {
            return resource.copy();
        }
        // not an R4 resource, which has no copy(): parse it for this test
        return inputReader.readSample(sample.json());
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
        List<CheckRun> runs = executionService.runChecksSequentially(children, ctx);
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
