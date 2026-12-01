using Automation.UI.Models;
using Automation.UI.Services;
using FluentAssertions;
using LantanaGroup.Automation.Generation;
using LantanaGroup.Link.Automation.Link.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.AutomationUI;

[Trait("Category", "UnitTests")]
public class LivePatientEventInjectorTests
{
    [Fact]
    public async Task OpenSession_applies_no_auto_census_until_explicitly_requested()
    {
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        var start = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);

        injector.OpenSession(
            runId,
            start,
            start.AddMinutes(10),
            poolSeeds:
            [
                new LivePatientSeed
                {
                    PatientId = "pat-remain",
                    Origin = LivePatientOrigin.Cohort,
                    Pattern = ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod
                }
            ]);

        injector.GetState(runId).Admitted.Should().BeEmpty();

        var admits = await injector.ApplyAutomaticAdmitsAsync(runId);
        admits.Should().ContainSingle(e => e.PatientId == "pat-remain" && e.Source == LiveEventSources.Pattern);
        injector.GetState(runId).ExpectedPopulation.Should().Equal("pat-remain");
    }

    [Fact]
    public async Task Hands_off_mixed_patterns_match_inclusion_rule()
    {
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        var start = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);

        injector.OpenSession(
            runId,
            start,
            start.AddMinutes(2),
            poolSeeds:
            [
                Seed("remain", ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod),
                Seed("discharged", ScheduledInpatientPattern.AdmittedDuringPeriodDischargedDuringPeriod),
                Seed("outside", ScheduledInpatientPattern.AdmittedAndDischargedBeforePeriod)
            ]);

        await injector.ApplyAutomaticAdmitsAsync(runId);
        await injector.ApplyAutomaticDischargesAsync(runId);
        await injector.FreezeAsync(runId);

        var state = injector.GetState(runId);
        state.ExpectedPopulation.Should().Equal("discharged", "remain");
        state.AcceptingInjections.Should().BeFalse();
        state.PoolTotals.Total.Should().Be(3);
    }

    [Fact]
    public async Task Generate_upload_and_reference_add_not_admitted_pool_entries()
    {
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        injector.OpenSession(runId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(5), generatedPatientIds: ["cohort-1"]);

        var generated = await injector.GeneratePoolPatientAsync(runId);
        var uploaded = await injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"upload-1"}""");
        var referenced = await injector.ReferencePoolPatientAsync(runId, "fhir-99");

        generated.Origin.Should().Be(LivePatientOrigin.Generated);
        generated.CensusState.Should().Be(LivePatientCensusState.NotAdmitted);
        uploaded.PatientId.Should().Be("upload-1");
        uploaded.Origin.Should().Be(LivePatientOrigin.Upload);
        referenced.PatientId.Should().Be("fhir-99");
        referenced.Origin.Should().Be(LivePatientOrigin.FhirId);

        var state = injector.GetState(runId);
        state.PoolTotals.Total.Should().Be(4);
        state.PoolTotals.NotAdmitted.Should().Be(4);
        state.ExpectedPopulation.Should().BeEmpty();

        var injects = injector.GetEvents(runId).Where(e => e.EventType == PatientEventType.Inject).ToList();
        injects.Should().HaveCount(3);
        injects.Select(e => e.Source).Should().Equal(LiveEventSources.Generated, LiveEventSources.Upload, LiveEventSources.FhirId);
        injects.Should().OnlyContain(e => e.TimestampUtc != default);
    }

    [Fact]
    public async Task Canceled_pool_provisioning_stays_canceled()
    {
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: new CancelingProvisioner());

        var act = async () => await injector.ReferencePoolPatientAsync(runId, "fhir-99");
        await act.Should().ThrowAsync<OperationCanceledException>();

        var throughManager = async () => await AutomationRunManager.InvokeLivePoolAsync(
            () => injector.ReferencePoolPatientAsync(runId, "fhir-99"),
            _ => { });
        await throughManager.Should().ThrowAsync<OperationCanceledException>();

        var fault = async () => await AutomationRunManager.InvokeLivePoolAsync(
            () => Task.FromException<LivePatientPoolEntry>(new InvalidOperationException("boom")),
            _ => { });
        (await fault.Should().ThrowAsync<LiveInjectionException>()).Which.StatusCode
            .Should().Be(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task Pool_ops_after_close_return_409()
    {
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        injector.OpenSession(runId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(5));
        await injector.FreezeAsync(runId);

        var act = async () => await injector.GeneratePoolPatientAsync(runId);
        var ex = await act.Should().ThrowAsync<LiveInjectionException>();
        ex.Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task Missing_session_returns_409()
    {
        var injector = CreateInjector();

        var act = async () => await injector.AdmitAsync(Guid.NewGuid(), "pat-1", LiveEventSources.API);
        var ex = await act.Should().ThrowAsync<LiveInjectionException>();
        ex.Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task Generate_upload_and_reference_use_provisioner_and_data_driven_expectation()
    {
        var provisioner = new RecordingProvisioner();
        var injector = CreateInjector(provisioner);
        var runId = Guid.NewGuid();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            generatedPatientIds: ["cohort-1"],
            patientProvisioner: provisioner);

        var generated = await injector.GeneratePoolPatientAsync(runId);
        var uploaded = await injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"upload-1"}""");
        var referenced = await injector.ReferencePoolPatientAsync(runId, "fhir-99");

        generated.PatientId.Should().Be("gen-appended");
        uploaded.PatientId.Should().Be("upload-appended");
        referenced.PatientId.Should().Be("ref-appended");
        provisioner.GenerateCalls.Should().Be(1);
        provisioner.UploadCalls.Should().Be(1);
        provisioner.ReferenceCalls.Should().Be(1);

        var state = injector.GetState(runId);
        state.ExpectedPopulation.Should().BeEmpty();
        state.Admitted.Should().BeEmpty();
        state.Pool.Should().Contain(p => p.PatientId == "gen-appended" && p.ExpectedInReport);
        state.Pool.Should().Contain(p => p.PatientId == "upload-appended" && p.ExpectedInReport);
        state.Pool.Should().Contain(p => p.PatientId == "ref-appended" && !p.ExpectedInReport);
        injector.GetEvents(runId).Where(e => e.EventType == PatientEventType.Inject)
            .Select(e => e.PatientId).Should().Equal("gen-appended", "upload-appended", "ref-appended");

        await injector.AdmitAsync(runId, "gen-appended", LiveEventSources.UI);
        injector.GetState(runId).ExpectedPopulation.Should().Equal("gen-appended");
    }

    [Fact]
    public async Task RecordActualPopulation_uses_caller_expected_not_census_union()
    {
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            poolSeeds:
            [
                Seed("remain", ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod),
                Seed("outside", ScheduledInpatientPattern.AdmittedAndDischargedAfterPeriod)
            ]);

        await injector.AdmitAsync(runId, "outside", LiveEventSources.UI);
        await injector.DischargeAsync(runId, "outside", LiveEventSources.UI);

        await injector.RecordActualPopulationAsync(
            runId,
            actualPopulation: ["remain"],
            expectedPopulation: ["remain"]);

        var diagnostics = injector.GetDiagnostics(runId);
        diagnostics.ExpectedPopulation.Should().Equal("remain");
        diagnostics.CurrentlyAdmitted.Should().BeEmpty();
        diagnostics.DischargedDuringWindow.Should().Equal("outside");
        diagnostics.InclusionPassed.Should().BeTrue();
        diagnostics.MissingFromReport.Should().BeEmpty();
    }

    [Fact]
    public async Task Admit_and_discharge_do_not_invoke_provisioner()
    {
        var provisioner = new RecordingProvisioner();
        var injector = CreateInjector(provisioner);
        var runId = Guid.NewGuid();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            poolSeeds:
            [
                Seed("remain", ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod)
            ],
            patientProvisioner: provisioner);

        await injector.AdmitAsync(runId, "remain", LiveEventSources.UI);
        await injector.DischargeAsync(runId, "remain", LiveEventSources.UI);

        provisioner.GenerateCalls.Should().Be(0);
        provisioner.UploadCalls.Should().Be(0);
        provisioner.ReferenceCalls.Should().Be(0);
        injector.GetState(runId).ExpectedPopulation.Should().Equal("remain");
        injector.GetState(runId).DischargedDuringWindow.Should().Equal("remain");
    }

    [Fact]
    public void Pool_builder_marks_imports_and_keeps_cohort_patterns()
    {
        var profiles = new List<PatientProfile>
        {
            new(
                new Dictionary<ProfiledMeasureType, MeasureEligibility>(),
                0,
                "s1",
                10,
                ScheduledInpatientPattern.AdmittedDuringPeriodDischargedDuringPeriod),
            new(
                new Dictionary<ProfiledMeasureType, MeasureEligibility>(),
                1,
                "s1",
                10,
                ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod)
        };

        var seeds = LivePatientPoolBuilder.Build(
            ["cohort-1", "import-1"],
            profiles,
            ["import-1", "import-2"]);

        seeds.Should().Contain(s => s.PatientId == "cohort-1" && s.Origin == LivePatientOrigin.Cohort && s.Pattern == ScheduledInpatientPattern.AdmittedDuringPeriodDischargedDuringPeriod);
        seeds.Should().Contain(s => s.PatientId == "import-1" && s.Origin == LivePatientOrigin.Import && s.Pattern == null);
        seeds.Should().Contain(s => s.PatientId == "import-2" && s.Origin == LivePatientOrigin.Import);
    }

    [Fact]
    public void Pool_builder_uses_manifest_expected_ids_not_census()
    {
        var profiles = new List<PatientProfile>
        {
            new(
                new Dictionary<ProfiledMeasureType, MeasureEligibility>(),
                0,
                "s1",
                10,
                ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod)
        };

        var seeds = LivePatientPoolBuilder.Build(
            ["remain", "outside"],
            profiles,
            importedPatientIds: null,
            expectedInReportPatientIds: new HashSet<string>(StringComparer.Ordinal) { "remain" });

        seeds.Should().Contain(s => s.PatientId == "remain" && s.ExpectedInReport == true);
        seeds.Should().Contain(s => s.PatientId == "outside" && s.ExpectedInReport == false);
    }

    [Fact]
    public async Task An_upload_in_flight_finishes_before_cleanup_reads_its_paths()
    {
        var created = new List<string>();
        var registry = new SharedEhrWorkRegistry();
        var runId = Guid.NewGuid();
        var other = Guid.NewGuid();
        const string ehr = "http://ehr.example/fhir";
        registry.Begin(runId, ehr, "10001");
        registry.Begin(other, ehr, "10002");

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            created.Add("Patient/live-1");
            registry.Claim(runId, ["Patient/live-1"]);
            return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
        });
        var injector = CreateInjector();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);

        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;

        var drain = injector.DrainProvisioningAsync(runId);
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!injector.IsProvisioningStopped(runId))
        {
            bound.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }

        drain.IsCompleted.Should().BeFalse("the drain has to wait for the upload that is still inside the provisioner");
        created.Should().BeEmpty();

        release.TrySetResult();
        await drain;
        await upload;

        created.Should().Equal("Patient/live-1");
        var reserved = registry.ReserveCleanup(
            runId,
            created,
            "10001",
            cleaningPaths: true,
            cleaningFacility: false);
        reserved.SafePaths.Should().Equal("Patient/live-1");
        registry.ReserveCleanup(
                other,
                created,
                "10002",
                cleaningPaths: true,
                cleaningFacility: false)
            .SafePaths.Should().BeEmpty();
        provisioner.UploadCalls.Should().Be(1);
    }

    [Fact]
    public async Task Provisioning_after_the_stop_is_refused_and_adds_nothing()
    {
        var provisioner = new RecordingProvisioner();
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        await injector.DrainProvisioningAsync(runId);

        var generate = async () => await injector.GeneratePoolPatientAsync(runId);
        var upload = async () => await injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"late"}""");
        var reference = async () => await injector.ReferencePoolPatientAsync(runId, "late-ref");

        (await generate.Should().ThrowAsync<LiveInjectionException>()).Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        (await upload.Should().ThrowAsync<LiveInjectionException>()).Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        (await reference.Should().ThrowAsync<LiveInjectionException>()).Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        provisioner.GenerateCalls.Should().Be(0);
        provisioner.UploadCalls.Should().Be(0);
        provisioner.ReferenceCalls.Should().Be(0);
        injector.GetState(runId).Pool.Should().BeEmpty();
    }

    [Fact]
    public async Task Cancellation_drains_the_upload_before_the_session_is_released()
    {
        var created = new List<string>();
        var registry = new SharedEhrWorkRegistry();
        var runId = Guid.NewGuid();
        var other = Guid.NewGuid();
        const string ehr = "http://ehr.example/fhir";
        registry.Begin(runId, ehr, "10001");
        registry.Begin(other, ehr, "10002");
        using var runCancel = new CancellationTokenSource();

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = ct.UnsafeRegister(
                static state => ((TaskCompletionSource)state!).TrySetResult(),
                canceled);
            await canceled.Task;
            ct.ThrowIfCancellationRequested();
            created.Add("Patient/should-not");
            registry.Claim(runId, ["Patient/should-not"]);
            return new LiveProvisionedPatient("should-not", ExpectedInReport: false);
        });
        var injector = CreateInjector();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner,
            runCancellation: runCancel.Token);

        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"should-not"}""");
        await entered.Task;

        injector.CloseSession(runId);
        injector.TryGetSession(runId, out _).Should().BeTrue();

        runCancel.Cancel();
        await injector.DrainProvisioningAsync(runId, runCancel.Token);

        var finished = async () => await upload;
        await finished.Should().ThrowAsync<OperationCanceledException>();
        created.Should().BeEmpty();
        provisioner.UploadCalls.Should().Be(1);
        registry.PathsHeldByOthers(other).Should().BeEmpty();

        var refused = async () => await injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"late"}""");
        (await refused.Should().ThrowAsync<LiveInjectionException>()).Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        provisioner.UploadCalls.Should().Be(1);

        registry.Release(runId);
        injector.CloseSession(runId);
        injector.TryGetSession(runId, out _).Should().BeFalse();
        registry.Begin(Guid.NewGuid(), ehr, "10009");
    }

    [Fact]
    public async Task A_close_during_an_upload_removes_the_session_when_the_upload_exits()
    {
        var created = new List<string>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            created.Add("Patient/live-1");
            return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
        });
        var injector = CreateInjector();
        var runId = Guid.NewGuid();
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);

        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;

        injector.CloseSession(runId);
        injector.TryGetSession(runId, out _).Should().BeTrue();

        release.TrySetResult();
        var entry = await upload;

        entry.PatientId.Should().Be("live-1");
        created.Should().Equal("Patient/live-1");
        injector.TryGetSession(runId, out _).Should().BeFalse();

        var refused = async () => await injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"late"}""");
        (await refused.Should().ThrowAsync<LiveInjectionException>()).Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        provisioner.UploadCalls.Should().Be(1);
    }

    [Fact]
    public void The_production_constructor_uses_the_fifteen_second_drain()
    {
        LiveProvisioningDrain.Timeout.Should().Be(TimeSpan.FromSeconds(15));
        LiveProvisioningDrain.DeferredNotice.Should().Be(
            "Live provisioning still running after 15s; cleanup and release will run when it finishes.");
        LiveProvisioningDrain.DeferredReleaseNotice.Should().Be(
            "Live provisioning still running after 15s; release will run when it finishes.");

        var services = new ServiceCollection();
        services.AddSingleton(Mock.Of<ISnapshotStore>());
        services.AddSingleton(Mock.Of<IHubContext<RunHub>>());
        services.AddLogging();
        services.AddSingleton<LivePatientEventInjector>();
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<LivePatientEventInjector>().Should().NotBeNull();
    }

    [Fact]
    public async Task An_idle_session_drains_as_completed_even_when_the_timeout_is_zero()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        injector.OpenSession(runId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(5));

        var drain = await injector.DrainProvisioningAsync(runId);

        drain.Should().Be(LiveProvisioningDrainResult.Completed);
    }

    [Fact]
    public async Task A_timed_out_drain_defers_cleanup_release_and_disposal_until_the_last_call_exits()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
        });
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;

        (await injector.DrainProvisioningAsync(runId)).Should().Be(LiveProvisioningDrainResult.TimedOut);

        var cleanup = 0;
        var released = 0;
        var disposed = 0;
        var scope = new LiveProvisioningScope();
        var noted = 0;
        var handoff = scope.AfterSuccessDrainAsync(
            LiveProvisioningDrainResult.TimedOut,
            inlineCleanup: () =>
            {
                Interlocked.Increment(ref cleanup);
                return Task.CompletedTask;
            },
            deferredCleanupAndRelease: async () =>
            {
                Interlocked.Increment(ref cleanup);
                Interlocked.Increment(ref released);
                Interlocked.Increment(ref disposed);
                await Task.CompletedTask;
            },
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => Interlocked.Increment(ref noted));

        await handoff;
        Volatile.Read(ref cleanup).Should().Be(0);
        Volatile.Read(ref released).Should().Be(0);
        Volatile.Read(ref disposed).Should().Be(0);
        noted.Should().Be(1);
        scope.IsClosed.Should().BeTrue();

        release.TrySetResult();
        await upload;

        Volatile.Read(ref cleanup).Should().Be(1);
        Volatile.Read(ref released).Should().Be(1);
        Volatile.Read(ref disposed).Should().Be(1);

        var extraRelease = 0;
        await scope.FinishAsync(
            () => injector.DrainProvisioningAsync(runId),
            inlineRelease: () =>
            {
                Interlocked.Increment(ref extraRelease);
                return Task.CompletedTask;
            },
            deferredRelease: () =>
            {
                Interlocked.Increment(ref extraRelease);
                return Task.CompletedTask;
            },
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => { });
        extraRelease.Should().Be(0, "the success handoff already owns release and disposal");

        var again = 0;
        await injector.DeferUntilProvisioningStopsAsync(runId, () =>
        {
            Interlocked.Increment(ref again);
            return Task.CompletedTask;
        });
        again.Should().Be(0);
    }

    [Fact]
    public async Task A_late_claim_during_the_timeout_is_released_when_the_call_exits()
    {
        var registry = new SharedEhrWorkRegistry();
        var runId = Guid.NewGuid();
        var other = Guid.NewGuid();
        const string ehr = "http://ehr.example/fhir";
        registry.Begin(runId, ehr, "10001");
        registry.Begin(other, ehr, "10002");

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowClaim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await allowClaim.Task.WaitAsync(ct);
            registry.Claim(runId, ["Patient/live-1"]);
            claimed.TrySetResult();
            await allowExit.Task.WaitAsync(ct);
            return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
        });
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;
        (await injector.DrainProvisioningAsync(runId)).Should().Be(LiveProvisioningDrainResult.TimedOut);

        var released = 0;
        var handoff = injector.DeferUntilProvisioningStopsAsync(runId, () =>
        {
            registry.Release(runId);
            Interlocked.Increment(ref released);
            return Task.CompletedTask;
        });

        Volatile.Read(ref released).Should().Be(0);
        allowClaim.TrySetResult();
        await claimed.Task;
        registry.PathsHeldByOthers(other).Should().Equal("Patient/live-1");
        Volatile.Read(ref released).Should().Be(0);

        allowExit.TrySetResult();
        await upload;
        await handoff;

        Volatile.Read(ref released).Should().Be(1);
        registry.PathsHeldByOthers(other).Should().BeEmpty();
    }

    [Fact]
    public async Task A_completed_drain_cleans_up_and_releases_inline_once()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        injector.OpenSession(runId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(5));
        var drain = await injector.DrainProvisioningAsync(runId);
        drain.Should().Be(LiveProvisioningDrainResult.Completed);

        var cleanup = 0;
        var release = 0;
        var scope = new LiveProvisioningScope();
        await scope.AfterSuccessDrainAsync(
            drain,
            inlineCleanup: () =>
            {
                Interlocked.Increment(ref cleanup);
                return Task.CompletedTask;
            },
            deferredCleanupAndRelease: () =>
            {
                Interlocked.Increment(ref cleanup);
                Interlocked.Increment(ref release);
                return Task.CompletedTask;
            },
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => throw new InvalidOperationException("A completed drain does not defer."));
        await scope.FinishAsync(
            () => injector.DrainProvisioningAsync(runId),
            inlineRelease: () =>
            {
                Interlocked.Increment(ref release);
                return Task.CompletedTask;
            },
            deferredRelease: () =>
            {
                Interlocked.Increment(ref release);
                return Task.CompletedTask;
            },
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => throw new InvalidOperationException("A completed drain does not defer."));

        cleanup.Should().Be(1);
        release.Should().Be(1);
        scope.IsClosed.Should().BeFalse();
    }

    [Fact]
    public async Task Cancel_and_failure_defer_release_only_while_a_call_is_in_flight()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new LiveProvisionedPatient("live-1", ExpectedInReport: false);
        });
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;

        var cleanup = 0;
        var released = 0;
        var scope = new LiveProvisioningScope();
        var finish = scope.FinishAsync(
            async () =>
            {
                var drain = await injector.DrainProvisioningAsync(runId);
                drain.Should().Be(LiveProvisioningDrainResult.TimedOut);
                return drain;
            },
            inlineRelease: () =>
            {
                Interlocked.Increment(ref released);
                return Task.CompletedTask;
            },
            deferredRelease: () =>
            {
                Interlocked.Increment(ref released);
                return Task.CompletedTask;
            },
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => { });

        await finish;
        Volatile.Read(ref cleanup).Should().Be(0);
        Volatile.Read(ref released).Should().Be(0);

        release.TrySetResult();
        await upload;
        Volatile.Read(ref released).Should().Be(1);
        Volatile.Read(ref cleanup).Should().Be(0);
    }

    [Fact]
    public async Task Cancel_and_failure_release_inline_when_the_drain_completes()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        injector.OpenSession(runId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(5));

        var released = 0;
        var scope = new LiveProvisioningScope();
        await scope.FinishAsync(
            () => injector.DrainProvisioningAsync(runId),
            inlineRelease: () =>
            {
                Interlocked.Increment(ref released);
                return Task.CompletedTask;
            },
            deferredRelease: () => throw new InvalidOperationException("A completed drain releases inline."),
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => throw new InvalidOperationException("A completed drain does not defer."));

        released.Should().Be(1);
        scope.IsClosed.Should().BeFalse();
    }

    [Fact]
    public async Task Work_still_runs_once_when_the_call_exits_as_the_handoff_is_registered()
    {
        for (var i = 0; i < 40; i++)
        {
            var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
            var runId = Guid.NewGuid();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var provisioner = new GatedProvisioner(async ct =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(ct);
                return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
            });
            injector.OpenSession(
                runId,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddMinutes(5),
                patientProvisioner: provisioner);
            var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
            await entered.Task;
            (await injector.DrainProvisioningAsync(runId)).Should().Be(LiveProvisioningDrainResult.TimedOut);

            var ran = 0;
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handoff = Task.Run(async () =>
            {
                started.TrySetResult();
                await injector.DeferUntilProvisioningStopsAsync(runId, () =>
                {
                    Interlocked.Increment(ref ran);
                    return Task.CompletedTask;
                });
            });
            await started.Task;
            release.TrySetResult();
            await Task.WhenAll(upload, handoff);
            Volatile.Read(ref ran).Should().Be(1);
        }
    }

    [Fact]
    public async Task A_call_that_exits_before_the_handoff_runs_the_work_immediately_and_once()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
        });
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;
        (await injector.DrainProvisioningAsync(runId)).Should().Be(LiveProvisioningDrainResult.TimedOut);

        release.TrySetResult();
        await upload;

        var ran = 0;
        var scope = new LiveProvisioningScope();
        await scope.AfterSuccessDrainAsync(
            LiveProvisioningDrainResult.TimedOut,
            inlineCleanup: () => throw new InvalidOperationException("The timed-out result stays deferred."),
            deferredCleanupAndRelease: () =>
            {
                Interlocked.Increment(ref ran);
                return Task.CompletedTask;
            },
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => { });

        ran.Should().Be(1);

        var extra = 0;
        await scope.FinishAsync(
            () => injector.DrainProvisioningAsync(runId),
            inlineRelease: () =>
            {
                Interlocked.Increment(ref extra);
                return Task.CompletedTask;
            },
            deferredRelease: () =>
            {
                Interlocked.Increment(ref extra);
                return Task.CompletedTask;
            },
            defer: work => injector.DeferUntilProvisioningStopsAsync(runId, work),
            noteDeferred: () => { });
        extra.Should().Be(0);
    }

    [Fact]
    public async Task Deferred_work_that_throws_does_not_fault_the_provisioning_call()
    {
        var logger = new ListLogger<LivePatientEventInjector>();
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero, logger: logger);
        var runId = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
        });
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;
        await injector.DrainProvisioningAsync(runId);
        await injector.DeferUntilProvisioningStopsAsync(runId, () => throw new InvalidOperationException("cleanup failed"));

        release.TrySetResult();
        var entry = await upload;

        entry.PatientId.Should().Be("live-1");
        logger.Messages.Should().Contain(message => message.Contains("Deferred cleanup", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Deferred_work_waits_for_every_in_flight_call()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        var entered = 0;
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            var which = Interlocked.Increment(ref entered);
            if (which == 1)
                await releaseFirst.Task.WaitAsync(ct);
            else
                await releaseSecond.Task.WaitAsync(ct);
            return new LiveProvisionedPatient("p" + which, ExpectedInReport: true);
        });
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        var first = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"p1"}""");
        var second = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"p2"}""");
        using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Volatile.Read(ref entered) < 2)
        {
            bound.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }

        (await injector.DrainProvisioningAsync(runId)).Should().Be(LiveProvisioningDrainResult.TimedOut);
        var ran = 0;
        await injector.DeferUntilProvisioningStopsAsync(runId, () =>
        {
            Interlocked.Increment(ref ran);
            return Task.CompletedTask;
        });

        releaseFirst.TrySetResult();
        await first;
        Volatile.Read(ref ran).Should().Be(0);

        releaseSecond.TrySetResult();
        await second;
        Volatile.Read(ref ran).Should().Be(1);
    }

    [Fact]
    public async Task Deferred_work_can_close_the_session_without_deadlocking()
    {
        var injector = CreateInjector(drainTimeout: TimeSpan.Zero);
        var runId = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provisioner = new GatedProvisioner(async ct =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new LiveProvisionedPatient("live-1", ExpectedInReport: true);
        });
        injector.OpenSession(
            runId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(5),
            patientProvisioner: provisioner);
        var upload = injector.UploadPoolPatientAsync(runId, """{"resourceType":"Patient","id":"live-1"}""");
        await entered.Task;
        await injector.DrainProvisioningAsync(runId);
        await injector.DeferUntilProvisioningStopsAsync(runId, () =>
        {
            injector.CloseSession(runId);
            return Task.CompletedTask;
        });

        release.TrySetResult();
        var entry = await upload;

        entry.PatientId.Should().Be("live-1");
        injector.TryGetSession(runId, out _).Should().BeFalse();
    }

    private static LivePatientSeed Seed(string id, ScheduledInpatientPattern pattern)
        => new()
        {
            PatientId = id,
            Origin = LivePatientOrigin.Cohort,
            Pattern = pattern
        };

    private static LivePatientEventInjector CreateInjector(
        ILivePatientProvisioner? provisioner = null,
        TimeSpan? drainTimeout = null,
        ILogger<LivePatientEventInjector>? logger = null)
    {
        _ = provisioner;
        var store = new Mock<ISnapshotStore>();
        store.Setup(s => s.SetDomainAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<LiveSimulationDiagnostics>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var clients = new Mock<IHubClients>();
        var proxy = new Mock<IClientProxy>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(proxy.Object);
        var hub = new Mock<IHubContext<RunHub>>();
        hub.SetupGet(h => h.Clients).Returns(clients.Object);

        return new LivePatientEventInjector(
            store.Object,
            hub.Object,
            logger ?? NullLogger<LivePatientEventInjector>.Instance,
            snapshotWrites: null,
            provisioningDrainTimeout: drainTimeout);
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }

    private sealed class RecordingProvisioner : ILivePatientProvisioner
    {
        public int GenerateCalls { get; private set; }
        public int UploadCalls { get; private set; }
        public int ReferenceCalls { get; private set; }

        public Task<LiveProvisionedPatient> GenerateQualifyingPatientAsync(CancellationToken cancellationToken)
        {
            GenerateCalls++;
            return Task.FromResult(new LiveProvisionedPatient("gen-appended", ExpectedInReport: true));
        }

        public Task<LiveProvisionedPatient> UploadPatientAsync(string content, string? fileName, CancellationToken cancellationToken)
        {
            UploadCalls++;
            return Task.FromResult(new LiveProvisionedPatient("upload-appended", ExpectedInReport: true));
        }

        public Task<LiveProvisionedPatient> ReferencePatientAsync(string patientId, CancellationToken cancellationToken)
        {
            ReferenceCalls++;
            return Task.FromResult(new LiveProvisionedPatient("ref-appended", ExpectedInReport: false));
        }
    }

    private sealed class GatedProvisioner(Func<CancellationToken, Task<LiveProvisionedPatient>> upload) : ILivePatientProvisioner
    {
        public int UploadCalls { get; private set; }

        public Task<LiveProvisionedPatient> GenerateQualifyingPatientAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new LiveProvisionedPatient("gen", ExpectedInReport: true));
        }

        public Task<LiveProvisionedPatient> UploadPatientAsync(string content, string? fileName, CancellationToken cancellationToken)
        {
            UploadCalls++;
            return upload(cancellationToken);
        }

        public Task<LiveProvisionedPatient> ReferencePatientAsync(string patientId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new LiveProvisionedPatient(patientId, ExpectedInReport: false));
        }
    }

    private sealed class CancelingProvisioner : ILivePatientProvisioner
    {
        public Task<LiveProvisionedPatient> GenerateQualifyingPatientAsync(CancellationToken cancellationToken)
            => throw new OperationCanceledException(cancellationToken);

        public Task<LiveProvisionedPatient> UploadPatientAsync(string content, string? fileName, CancellationToken cancellationToken)
            => throw new OperationCanceledException(cancellationToken);

        public Task<LiveProvisionedPatient> ReferencePatientAsync(string patientId, CancellationToken cancellationToken)
            => throw new OperationCanceledException(cancellationToken);
    }
}
