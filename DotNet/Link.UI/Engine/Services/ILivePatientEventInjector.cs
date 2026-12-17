using Automation.UI.Models;

namespace Automation.UI.Services;

public enum LiveProvisioningDrainResult
{
    Completed,
    TimedOut
}

public static class LiveProvisioningDrain
{
    public const int TimeoutSeconds = 15;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(TimeoutSeconds);

    public const string DeferredNotice =
        "Live provisioning still running after 15s; cleanup and release will run when it finishes.";

    public const string DeferredReleaseNotice =
        "Live provisioning still running after 15s; release will run when it finishes.";
}

public interface ILiveCensusPublisher
{
    Task PublishAsync(PatientEventType eventType, string patientId, CancellationToken cancellationToken);
}

public sealed record LiveProvisionedPatient(string PatientId, bool ExpectedInReport);

public interface ILivePatientProvisioner
{
    Task<LiveProvisionedPatient> GenerateQualifyingPatientAsync(CancellationToken cancellationToken);
    Task<LiveProvisionedPatient> UploadPatientAsync(string content, string? fileName, CancellationToken cancellationToken);
    Task<LiveProvisionedPatient> ReferencePatientAsync(string patientId, CancellationToken cancellationToken);
}

public interface ILivePatientEventInjector
{
    LiveExpectedStateTracker OpenSession(
        Guid runId,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        IEnumerable<string>? generatedPatientIds = null,
        ILiveCensusPublisher? censusPublisher = null,
        IEnumerable<LivePatientSeed>? poolSeeds = null,
        ILivePatientProvisioner? patientProvisioner = null,
        CancellationToken runCancellation = default);

    bool TryGetSession(Guid runId, out LiveExpectedStateTracker tracker);

    Task<IReadOnlyList<PatientStateEvent>> ApplyAutomaticAdmitsAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PatientStateEvent>> ApplyAutomaticDischargesAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<PatientStateEvent> AdmitAsync(
        Guid runId,
        string? patientId,
        string? source,
        string? notes = null,
        CancellationToken cancellationToken = default);

    Task<PatientStateEvent> DischargeAsync(
        Guid runId,
        string patientId,
        string? source,
        string? notes = null,
        CancellationToken cancellationToken = default);

    Task<LivePatientPoolEntry> GeneratePoolPatientAsync(
        Guid runId,
        string? source = null,
        CancellationToken cancellationToken = default);

    Task<LivePatientPoolEntry> UploadPoolPatientAsync(
        Guid runId,
        string content,
        string? fileName = null,
        string? source = null,
        CancellationToken cancellationToken = default);

    Task<LivePatientPoolEntry> ReferencePoolPatientAsync(
        Guid runId,
        string patientId,
        string? source = null,
        CancellationToken cancellationToken = default);

    IReadOnlyList<PatientStateEvent> GetEvents(Guid runId);

    Task<IReadOnlyList<PatientStateEvent>> GetEventsAsync(Guid runId, CancellationToken cancellationToken = default);

    LivePatientStateSnapshot GetState(Guid runId);

    Task<LivePatientStateSnapshot> GetStateAsync(Guid runId, CancellationToken cancellationToken = default);

    LiveSimulationDiagnostics GetDiagnostics(Guid runId);

    Task<LiveSimulationDiagnostics> GetDiagnosticsAsync(Guid runId, CancellationToken cancellationToken = default);

    Task NotifyWindowClosingAsync(Guid runId, DateTimeOffset closeTime, CancellationToken cancellationToken = default);

    Task FreezeAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Refuses new generate, upload, and reference calls and waits for the ones
    /// already running. A cancelled token cancels those calls. The wait is bounded.
    /// <see cref="LiveProvisioningDrainResult.TimedOut"/> means a call was still
    /// running when the wait ended. That call may still be using run-scoped services.
    /// </summary>
    Task<LiveProvisioningDrainResult> DrainProvisioningAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="work"/> once, now if provisioning is already idle,
    /// otherwise when the last in-flight call exits. A second call does nothing.
    /// Failures are logged and do not escape to the caller.
    /// </summary>
    Task DeferUntilProvisioningStopsAsync(Guid runId, Func<Task> work);

    Task RecordActualPopulationAsync(
        Guid runId,
        IEnumerable<string> actualPopulation,
        IEnumerable<string>? expectedPopulation = null,
        CancellationToken cancellationToken = default);

    void CloseSession(Guid runId);
}
