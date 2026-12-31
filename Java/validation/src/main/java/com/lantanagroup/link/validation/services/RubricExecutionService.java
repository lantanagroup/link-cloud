package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.exceptions.PayloadParseException;
import com.lantanagroup.link.validation.models.EvaluateRequestDto;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.FindingDto;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.models.SubjectDto;
import com.lantanagroup.link.validation.models.ValidationResultEnvelope;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.services.categoryoverride.CategoryOverrideEngine;
import com.lantanagroup.link.validation.services.execution.BundleReferenceResolver;
import com.lantanagroup.link.validation.services.execution.CheckExecutionResult;
import com.lantanagroup.link.validation.services.execution.CheckExecutorRegistry;
import com.lantanagroup.link.validation.services.execution.CheckOutcome;
import com.lantanagroup.link.validation.services.execution.CheckRun;
import com.lantanagroup.link.validation.services.execution.EvaluatedFinding;
import com.lantanagroup.link.validation.services.scoring.NumericScoreAggregator;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.utils.DateTimeUtils;
import com.lantanagroup.link.shared.utils.LogUtils;
import lombok.extern.slf4j.Slf4j;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.Bundle;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Service;

import java.time.OffsetDateTime;
import java.util.*;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.Executor;
import java.util.stream.Collectors;
import java.util.stream.IntStream;

@Service
@Slf4j
public class RubricExecutionService {

    /** The code of the finding a check gets when it throws while running. */
    public static final String CHECK_EXECUTION_ERROR = "check-execution-error";

    private final RubricVersionResolver versionResolver;
    private final RubricVersionRepository rubricVersionRepository;
    private final CheckExecutorRegistry executorRegistry;
    private final ResultEnvelopeAssembler envelopeAssembler;
    private final CategoryOverrideEngine categoryOverrideEngine;
    private final ScoreAggregator scoreAggregator;
    private final RubricResultPersister resultPersister;
    private final FhirContext fhirContext;
    private final ObjectMapper objectMapper;
    private final Executor checkExecutorPool;
    private final BundleReferenceResolver referenceResolver;

    private final boolean parallel;

    public RubricExecutionService(RubricVersionResolver versionResolver,
                                  RubricVersionRepository rubricVersionRepository,
                                  CheckExecutorRegistry executorRegistry,
                                  ResultEnvelopeAssembler envelopeAssembler,
                                  CategoryOverrideEngine categoryOverrideEngine,
                                  ScoreAggregator scoreAggregator,
                                  RubricResultPersister resultPersister,
                                  FhirContext fhirContext,
                                  ObjectMapper objectMapper,
                                  @Qualifier("checkExecutorPool") Executor checkExecutorPool,
                                  BundleReferenceResolver referenceResolver,
                                  @Value("${vaas.checks.parallel:false}") boolean parallel) {
        this.versionResolver = versionResolver;
        this.rubricVersionRepository = rubricVersionRepository;
        this.executorRegistry = executorRegistry;
        this.envelopeAssembler = envelopeAssembler;
        this.categoryOverrideEngine = categoryOverrideEngine;
        this.scoreAggregator = scoreAggregator;
        this.resultPersister = resultPersister;
        this.fhirContext = fhirContext;
        this.objectMapper = objectMapper;
        this.checkExecutorPool = checkExecutorPool;
        this.referenceResolver = referenceResolver;
        this.parallel = parallel;
        log.info("Rubric check execution mode: {} (vaas.checks.parallel={})",
                parallel ? "parallel fan-out" : "sequential", parallel);
    }


    /** Evaluates a payload received as JSON (the REST endpoints). */
    public ValidationResultEnvelope evaluate(
            String rubricId, String semver, EvaluateRequestDto request, boolean persist, String correlationId) {
        OffsetDateTime requestedAt = DateTimeUtils.now();
        return evaluate(rubricId, semver, request.getSubject(), request.getContext(),
                parseResource(request.getPayload()), request.getPayload(), persist, correlationId, requestedAt);
    }

    /**
     * Evaluates a resource the caller has already parsed (the Kafka consumers), so it isn't encoded to JSON and
     * parsed again. The resource is read, not changed.
     */
    public ValidationResultEnvelope evaluate(
            String rubricId, String semver, SubjectDto subject, IBaseResource resource, boolean persist,
            String correlationId) {
        OffsetDateTime requestedAt = DateTimeUtils.now();
        return evaluate(rubricId, semver, subject, null, resource, null, persist, correlationId, requestedAt);
    }

    /**
     * The live checks of one rubric version, from the same cached snapshot an evaluation reads, so a caller holding
     * an envelope can look up the checks behind its findings. Detached: never save them.
     */
    public List<RubricCheck> resolveChecks(String rubricId, String semver) {
        return versionResolver.checksOf(rubricId, semver);
    }

    private ValidationResultEnvelope evaluate(
            String rubricId, String semver, SubjectDto subject, Map<String, Object> requestContext,
            IBaseResource resource, JsonNode rawPayload, boolean persist, String correlationId,
            OffsetDateTime requestedAt) {

        // the resolver returns version + checks together (soft-deleted checks already excluded)
        RubricVersionResolver.ResolvedRubric resolved = versionResolver.resolve(rubricId, semver, persist);
        RubricVersion version = resolved.version();
        List<RubricCheck> checks = resolved.checks();
        log.debug("Resolved rubric {} v{} ({})", version.getRubricId(), version.getSemver(),
                version.getRubricVersionId());

        ExecutionContext ctx = newContext(subject, requestContext, resource, rawPayload, correlationId, requestedAt);

        List<RubricCheck> enabled = checks.stream()
                .filter(RubricCheck::isEnabled)
                .collect(Collectors.toList());

        List<CheckRun> runs = runChecks(enabled, ctx);

        CollectedRuns collected = collect(runs);
        List<EvaluatedFinding> evaluated = collected.findings();
        List<CheckExecutionResult> checkResults = collected.checkResults();
        Map<String, Double> checkDurations = collected.checkDurations();

        OffsetDateTime completedAt = DateTimeUtils.now();
        ResultEnvelopeAssembler.AssembleOutput out =
                envelopeAssembler.assemble(ctx, version, evaluated, checkResults, checkDurations, completedAt);

        if (persist) {
            resultPersister.persist(out.resultEntity(), out.findingEntities());
            // finding ids are DB-sequence-generated during persist(); backfill them into the
            // response DTOs, which were built beforehand in assemble() and are index-aligned
            // with findingEntities.
            List<FindingDto> findingDtos = out.envelope().getFindings();
            List<RubricFinding> findingEntities = out.findingEntities();
            for (int i = 0; i < findingDtos.size(); i++) {
                findingDtos.get(i).setId(findingEntities.get(i).getFindingId());
            }
            // the one INFO line per evaluation; each check's own summary is DEBUG, as there are about a
            // hundred of them per patient
            log.info("Rubric {} v{} evaluated for facility {} patient {} report {}: {}, {} check(s), "
                            + "{} finding(s), in {} ms",
                    LogUtils.sanitize(version.getRubricId()), LogUtils.sanitize(version.getSemver()),
                    LogUtils.sanitize(subject != null ? subject.getFacilityId() : null),
                    LogUtils.sanitize(subject != null ? subject.getPatientId() : null),
                    LogUtils.sanitize(subject != null ? subject.getReportId() : null),
                    out.resultEntity().getStatus(), enabled.size(), evaluated.size(),
                    java.time.Duration.between(requestedAt, completedAt).toMillis());
        } else {
            rubricVersionRepository.recordDryRun(
                    version.getRubricVersionId(), out.resultEntity().getStatus(), completedAt);
            log.info("Recorded dry run for rubric {} v{}: {}",
                    version.getRubricId(), version.getSemver(), out.resultEntity().getStatus());
        }
        return out.envelope();
    }

    /**
     * Runs of checks as scoring takes them: all findings in check order, each check's status (every check, pass or
     * fail) so check-based scoring policies can score, and each check's duration. An evaluation of a rubric and a
     * test of checks score from this.
     */
    public static CollectedRuns collect(List<CheckRun> runs) {
        List<EvaluatedFinding> evaluated = new ArrayList<>();
        List<CheckExecutionResult> checkResults = new ArrayList<>(runs.size());
        Map<String, Double> checkDurations = new LinkedHashMap<>();
        for (CheckRun run : runs) {
            evaluated.addAll(run.findings());
            checkResults.add(CheckExecutionResult.builder()
                    .checkLocalId(run.check().getCheckLocalId())
                    .dimension(run.check().getDimension())
                    .status(run.status())
                    // weight and executionError are only used by numeric scoring
                    .weight(run.check().getWeight() != null
                            ? run.check().getWeight()
                            : NumericScoreAggregator.DEFAULT_WEIGHT)
                    .executionError(run.findings().stream()
                            .anyMatch(f -> CHECK_EXECUTION_ERROR.equals(f.raw().getCode())))
                    .build());
            checkDurations.put(run.check().getCheckLocalId(), run.durationMs());
        }
        return new CollectedRuns(evaluated, checkResults, checkDurations);
    }

    /** See {@link #collect}. */
    public record CollectedRuns(List<EvaluatedFinding> findings, List<CheckExecutionResult> checkResults,
                                Map<String, Double> checkDurations) {
    }

    /**
     * The context checks run in, for a resource that is not part of a rubric evaluation: no subject and no request
     * variables. A Bundle's entries are what most checks look at.
     */
    public ExecutionContext newContext(IBaseResource resource, String correlationId) {
        return newContext(null, null, resource, null, correlationId, DateTimeUtils.now());
    }

    private ExecutionContext newContext(SubjectDto subject, Map<String, Object> requestContext, IBaseResource resource,
                                        JsonNode rawPayload, String correlationId, OffsetDateTime requestedAt) {
        Map<String, Object> contextVars = new HashMap<>();
        if (requestContext != null) contextVars.putAll(requestContext);

        List<IBaseResource> bundleEntries = Collections.emptyList();
        if (resource instanceof Bundle bundle) {
            bundleEntries = bundle.getEntry().stream()
                    .filter(e -> e.getResource() != null)
                    .map(Bundle.BundleEntryComponent::getResource)
                    .collect(Collectors.toList());
            log.debug("Bundle payload — extracted {} entries", bundleEntries.size());
        }

        return ExecutionContext.builder()
                .requestId(UUID.randomUUID())
                .correlationId(correlationId)
                .subject(subject)
                .resource(resource)
                .bundleEntries(bundleEntries)
                .referenceIndex(BundleReferenceResolver.buildIndex(bundleEntries))
                .rawPayload(rawPayload)
                .contextVars(contextVars)
                .requestedAt(requestedAt)
                .build();
    }

    /**
     * Runs checks against the context's resource the way every evaluation does: each through its executor, one after
     * another or in parallel ({@code vaas.checks.parallel}), a check that throws reported as a
     * {@code check-execution-error} finding, then the category override over all the findings, then each check's
     * status from its own findings. Nothing is saved. The caller decides which checks run: pass only enabled ones.
     *
     * @return one run per check, in the order given
     */
    public List<CheckRun> runChecks(List<RubricCheck> checks, ExecutionContext ctx) {
        return runChecks(checks, ctx, parallel);
    }

    /**
     * {@link #runChecks(List, ExecutionContext)}, but on the caller's thread, one check after another, whatever
     * {@code vaas.checks.parallel} says: for a caller that must not take threads from the check pool the Kafka
     * pipeline uses, such as $test-checks.
     */
    public List<CheckRun> runChecksSequentially(List<RubricCheck> checks, ExecutionContext ctx) {
        return runChecks(checks, ctx, false);
    }

    private List<CheckRun> runChecks(List<RubricCheck> checks, ExecutionContext ctx, boolean inParallel) {
        List<CheckOutcome> outcomes = inParallel
                ? runParallel(checks, ctx, ctx.getResource())
                : runSequential(checks, ctx, ctx.getResource());

        List<RawFinding> allFindings = new ArrayList<>();
        List<CheckSlice> slices = new ArrayList<>(outcomes.size());
        for (CheckOutcome outcome : outcomes) {
            int from = allFindings.size();
            allFindings.addAll(outcome.findings());
            slices.add(new CheckSlice(from, allFindings.size()));
        }

        List<EvaluatedFinding> evaluated = categoryOverrideEngine.apply(allFindings);
        if (evaluated.size() != allFindings.size()) {
            throw new IllegalStateException(String.format(
                    "Category override returned %d finding(s) for %d input(s); slices would be misaligned",
                    evaluated.size(), allFindings.size()));
        }

        // outcomes are in the order of the checks, whether they ran one after another or in parallel
        List<CheckRun> runs = new ArrayList<>(slices.size());
        for (int i = 0; i < slices.size(); i++) {
            List<EvaluatedFinding> findings = List.copyOf(slices.get(i).findingsIn(evaluated));
            runs.add(new CheckRun(checks.get(i), findings, scoreAggregator.collapseCheckStatus(findings),
                    outcomes.get(i).durationMs()));
        }
        return runs;
    }

    private List<CheckOutcome> runSequential(List<RubricCheck> checks, ExecutionContext ctx, IBaseResource resource) {
        List<CheckOutcome> outcomes = new ArrayList<>(checks.size());
        for (RubricCheck c : checks) {
            outcomes.add(runOne(c, ctx, resource));
        }
        return outcomes;
    }

    private List<CheckOutcome> runParallel(List<RubricCheck> checks, ExecutionContext ctx, IBaseResource resource) {
        // The slowest checks are handed out first. When the pool is full a check runs on this thread, and the ones
        // after it wait: that must not be behind a check that takes seconds. The outcomes keep the order of the checks.
        List<CompletableFuture<CheckOutcome>> futures = new ArrayList<>(Collections.nCopies(checks.size(), null));
        IntStream.range(0, checks.size()).boxed()
                .sorted(Comparator.comparingInt(i -> startOrder(checks.get(i).getType())))
                .forEach(i -> futures.set(i, CompletableFuture.supplyAsync(
                        () -> runOne(checks.get(i), ctx, resource), checkExecutorPool)));

        CompletableFuture.allOf(futures.toArray(new CompletableFuture[0])).join();

        return futures.stream()
                .map(CompletableFuture::join)
                .collect(Collectors.toList());
    }

    private static int startOrder(CheckType type) {
        if (type == CheckType.FHIR_CONFORMANCE) {
            return 0;
        }
        return type == CheckType.TERMINOLOGY || type == CheckType.VALUESET ? 1 : 2;
    }

    private CheckOutcome runOne(RubricCheck c, ExecutionContext ctx, IBaseResource resource) {
        long startNanos = System.nanoTime();
        List<RawFinding> findings;

        referenceResolver.bind(ctx.getReferenceIndex());
        try {
            findings = executorRegistry.get(c.getType()).execute(c, ctx);
            findings.forEach(f -> f.setCheckId(c.getCheckId()));
        } catch (Exception e) {
            log.error("Check {} ({}) failed during execution", LogUtils.sanitize(c.getCheckLocalId()), c.getType(), e);
            findings = List.of(RawFinding.builder()
                    .checkId(c.getCheckId())
                    .checkLocalId(c.getCheckLocalId())
                    .dimension(c.getDimension())
                    .severity(Severity.ERROR)
                    .code(CHECK_EXECUTION_ERROR)
                    .message("Check execution failed")
                    // a context can have no resource; the failure must still be reported, not become an NPE
                    .location(resource != null ? resource.fhirType() : null)
                    .build());
        } finally {
            referenceResolver.clear();
        }
        // nanoTime-based so sub-millisecond checks (the common case) don't truncate to 0
        double durationMs = Math.round((System.nanoTime() - startNanos) / 1_000_000.0 * 100) / 100.0;
        return new CheckOutcome(c.getCheckLocalId(), findings, durationMs);
    }

    private IBaseResource parseResource(JsonNode payload) {
        try {
            return fhirContext.newJsonParser().parseResource(objectMapper.writeValueAsString(payload));
        } catch (Exception e) {
            throw new PayloadParseException("Failed to parse FHIR payload: " + e.getMessage(), e);
        }
    }

    private record CheckSlice(int fromIndex, int toIndex) {
        List<EvaluatedFinding> findingsIn(List<EvaluatedFinding> evaluated) {
            return evaluated.subList(fromIndex, toIndex);
        }
    }
}
