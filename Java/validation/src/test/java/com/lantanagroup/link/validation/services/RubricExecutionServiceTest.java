package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.EvaluateRequestDto;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.FindingDto;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.models.SubjectDto;
import com.lantanagroup.link.validation.models.ValidationResultEnvelope;
import com.lantanagroup.link.validation.configs.ValidationPolicyConfig;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.services.categoryoverride.CategoryOverrideEngine;
import com.lantanagroup.link.validation.services.categoryoverride.CategorySequenceProvider;
import com.lantanagroup.link.validation.services.execution.CheckExecutor;
import com.lantanagroup.link.validation.services.execution.CheckExecutorRegistry;
import com.lantanagroup.link.validation.services.execution.EvaluatedFinding;
import com.lantanagroup.link.validation.services.scoring.FindingStatusResolver;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;

import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyList;
import static org.mockito.ArgumentMatchers.anyMap;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

class RubricExecutionServiceTest {

    private final RubricVersionResolver resolver = mock(RubricVersionResolver.class);
    private final RubricVersionRepository versionRepository = mock(RubricVersionRepository.class);
    private final CheckExecutorRegistry registry = mock(CheckExecutorRegistry.class);
    private final ResultEnvelopeAssembler assembler = mock(ResultEnvelopeAssembler.class);
    private final RubricResultPersister resultPersister = mock(RubricResultPersister.class);
    private final FhirContext fhirContext = FhirContext.forR4();
    private final ObjectMapper objectMapper = new ObjectMapper();

    // A real override engine on its default (disabled) configuration, so these cases keep
    // asserting the pre-override behaviour end to end rather than through a mocked engine.
    private final CategoryOverrideEngine overrideEngine = new CategoryOverrideEngine(
            mock(CategorizationService.class), new CategorySequenceProvider(objectMapper),
            new ValidationPolicyConfig());

    // Sequential mode (parallel=false), so the pool is never touched — a synchronous executor suffices.
    private final RubricExecutionService service = new RubricExecutionService(
            resolver, versionRepository, registry, assembler, overrideEngine,
            new ScoreAggregator(new FindingStatusResolver()), resultPersister, fhirContext, objectMapper,
            Runnable::run, new com.lantanagroup.link.validation.services.execution.BundleReferenceResolver(), false);

    private final Long versionId = 1L;
    private final RubricVersion version = RubricVersion.builder()
            .rubricId("piqi.core").semver("1.0.0").rubricVersionId(versionId).checksum("abc").build();

    private EvaluateRequestDto request() throws Exception {
        JsonNode payload = objectMapper.readTree("{\"resourceType\":\"Patient\",\"id\":\"p1\"}");
        return EvaluateRequestDto.builder()
                .subject(SubjectDto.builder().facilityId("f1").build())
                .payload(payload)
                .build();
    }

    private static RubricCheck check(boolean enabled) {
        return RubricCheck.builder()
                .checkId(100L)
                .checkLocalId("c1")
                .type(CheckType.FHIRPATH)
                .dimension(PiqiDimension.CONFORMANCE)
                .enabled(enabled)
                .build();
    }

    private ResultEnvelopeAssembler.AssembleOutput stubAssembler() {
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder()
                .requestId(UUID.randomUUID())
                .findings(new ArrayList<>(List.of(FindingDto.builder().build())))
                .build();
        RubricResult resultEntity = RubricResult.builder()
                .status(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS)
                .build();
        List<RubricFinding> findingEntities = new ArrayList<>(List.of(RubricFinding.builder().build()));
        ResultEnvelopeAssembler.AssembleOutput out =
                new ResultEnvelopeAssembler.AssembleOutput(envelope, resultEntity, findingEntities);
        when(assembler.assemble(any(ExecutionContext.class), eq(version), anyList(), anyList(), anyMap(), any(OffsetDateTime.class)))
                .thenReturn(out);
        return out;
    }

    @Test
    @DisplayName("evaluate(persist=true) runs checks, assembles, and persists result + findings")
    void evaluatePersistsWhenRequested() throws Exception {
        RubricCheck c = check(true);
        when(resolver.resolve("piqi.core", "1.0.0", true))
                .thenReturn(new RubricVersionResolver.ResolvedRubric(version, List.of(c)));
        CheckExecutor executor = mock(CheckExecutor.class);
        when(executor.execute(eq(c), any(ExecutionContext.class)))
                .thenReturn(List.of(RawFinding.builder().checkLocalId("c1").dimension(PiqiDimension.CONFORMANCE)
                        .severity(Severity.ERROR).code("x").build()));
        when(registry.get(CheckType.FHIRPATH)).thenReturn(executor);
        ResultEnvelopeAssembler.AssembleOutput out = stubAssembler();

        ValidationResultEnvelope result = service.evaluate("piqi.core", "1.0.0", request(), true, "test-correlation-id");

        assertThat(result).isSameAs(out.envelope());
        verify(resultPersister).persist(out.resultEntity(), out.findingEntities());
        // a real evaluation must not masquerade as a dry run on the version
        verify(versionRepository, never()).recordDryRun(any(), any(), any());
    }

    @Test
    @DisplayName("evaluate(persist=false) is a dry run: no result row, but the outcome is recorded on the version")
    void dryRunDoesNotPersist() throws Exception {
        when(resolver.resolve("piqi.core", "1.0.0", false))
                .thenReturn(new RubricVersionResolver.ResolvedRubric(version, List.of()));
        stubAssembler();

        service.evaluate("piqi.core", "1.0.0", request(), false, "test-correlation-id");

        verify(resultPersister, never()).persist(any(), any());
        verify(versionRepository).recordDryRun(
                eq(versionId), eq(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS), any(OffsetDateTime.class));
    }

    @Test
    @DisplayName("disabled checks are skipped — no executor is resolved for them")
    void disabledChecksAreSkipped() throws Exception {
        when(resolver.resolve("piqi.core", "1.0.0", true))
                .thenReturn(new RubricVersionResolver.ResolvedRubric(version, List.of(check(false))));
        stubAssembler();

        service.evaluate("piqi.core", "1.0.0", request(), true, "test-correlation-id");

        verify(registry, never()).get(any());
    }

    @Test
    @DisplayName("a check executor that throws yields a check-execution-error finding instead of failing")
    void executorFailureBecomesErrorFinding() throws Exception {
        RubricCheck c = check(true);
        when(resolver.resolve("piqi.core", "1.0.0", true))
                .thenReturn(new RubricVersionResolver.ResolvedRubric(version, List.of(c)));
        CheckExecutor executor = mock(CheckExecutor.class);
        when(executor.execute(any(), any())).thenThrow(new RuntimeException("boom"));
        when(registry.get(CheckType.FHIRPATH)).thenReturn(executor);
        stubAssembler();

        service.evaluate("piqi.core", "1.0.0", request(), true, "test-correlation-id");

        @SuppressWarnings("unchecked")
        ArgumentCaptor<List<EvaluatedFinding>> captor = ArgumentCaptor.forClass(List.class);
        verify(assembler).assemble(any(ExecutionContext.class), eq(version), captor.capture(),
                anyList(), anyMap(), any(OffsetDateTime.class));
        assertThat(captor.getValue())
                .anySatisfy(f -> assertThat(f.raw().getCode()).isEqualTo("check-execution-error"));
        // the failure finding still carries the originating check_id so it can be persisted
        assertThat(captor.getValue())
                .anySatisfy(f -> assertThat(f.raw().getCheckId()).isEqualTo(c.getCheckId()));
    }

    @Test
    @DisplayName("a check that throws in a context with no resource is still a check-execution-error finding, not an NPE")
    void executorFailureWithoutResource() {
        RubricCheck c = check(true);
        CheckExecutor executor = mock(CheckExecutor.class);
        when(executor.execute(any(), any())).thenThrow(new RuntimeException("boom"));
        when(registry.get(CheckType.FHIRPATH)).thenReturn(executor);

        var runs = service.runChecks(List.of(c), service.newContext(null, "corr"));

        assertThat(runs).hasSize(1);
        assertThat(runs.get(0).findings()).singleElement().satisfies(f -> {
            assertThat(f.raw().getCode()).isEqualTo("check-execution-error");
            assertThat(f.raw().getLocation()).isNull();
        });
    }

    @Test
    @DisplayName("the originating check_id is stamped onto findings the executor returns (real FK, not the local id)")
    void stampsRealCheckIdOntoFindings() throws Exception {
        RubricCheck c = check(true);
        when(resolver.resolve("piqi.core", "1.0.0", true))
                .thenReturn(new RubricVersionResolver.ResolvedRubric(version, List.of(c)));
        CheckExecutor executor = mock(CheckExecutor.class);
        // executor returns a finding WITHOUT a checkId — the service must stamp it from the check
        when(executor.execute(eq(c), any(ExecutionContext.class)))
                .thenReturn(List.of(RawFinding.builder().checkLocalId("c1").dimension(PiqiDimension.CONFORMANCE)
                        .severity(Severity.ERROR).code("x").build()));
        when(registry.get(CheckType.FHIRPATH)).thenReturn(executor);
        stubAssembler();

        service.evaluate("piqi.core", "1.0.0", request(), true, "test-correlation-id");

        @SuppressWarnings("unchecked")
        ArgumentCaptor<List<EvaluatedFinding>> captor = ArgumentCaptor.forClass(List.class);
        verify(assembler).assemble(any(ExecutionContext.class), eq(version), captor.capture(),
                anyList(), anyMap(), any(OffsetDateTime.class));
        assertThat(captor.getValue()).allSatisfy(f -> assertThat(f.raw().getCheckId()).isEqualTo(c.getCheckId()));
    }
}
