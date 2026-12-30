using System.Text.RegularExpressions;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Automation;
using LantanaGroup.Link.Automation.Link.Models;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Tenant;

namespace LantanaGroup.Link.Automation.Link.Helpers;

/// <summary>
/// Centralised post-run cleanup logic.
/// Both the Automation UI and the backend E2E tests call through here
/// so cleanup behaviour stays consistent across consumers.
/// </summary>
public static class RunCleanupHelper
{
    /// <summary>
    /// Runs the cleanup steps whose flags are already on in <paramref name="config"/>.
    /// Returns immediately unless <paramref name="runSucceeded"/> is true, so a failed
    /// or cancelled run keeps its data even if a caller passes the flags through.
    /// The caller also decides facility ownership before turning service cleanup on.
    /// </summary>
    public static async Task CleanupAfterRunAsync(
        TestScenarioConfig config,
        IFacilityServiceClient facilityClient,
        INormalizationServiceClient normalizationClient,
        IDataAcquisitionServiceClient dataAcqClient,
        IQueryDispatchServiceClient queryDispatchClient,
        IReportServiceClient reportClient,
        FhirDataLoader fhirDataLoader,
        IAutomationOutput output,
        string facilityId,
        string? reportId,
        bool runSucceeded,
        ICensusServiceClient censusClient,
        CancellationToken cancellationToken = default)
    {
        if (!runSucceeded)
            return;

        if (config.CleanupServiceData)
        {
            await FacilitySetupHelper.CleanupFacilityAsync(
                facilityClient, normalizationClient, dataAcqClient, queryDispatchClient,
                output, facilityId);

            await FacilitySetupHelper.DeleteRunConfigurationsAsync(
                censusClient, dataAcqClient, output, facilityId, cancellationToken);

            await FacilitySetupHelper.SoftDeleteRunDataAsync(
                reportClient, dataAcqClient, queryDispatchClient,
                output, facilityId, reportId ?? string.Empty);
        }

        if (config.CleanupFhirData)
        {
            fhirDataLoader.DeleteResourcesWithExpunge(output);
        }
    }

    /// <summary>
    /// Stops work that is still moving: abort Kafka consumers, cancel DA retries,
    /// disable census jobs. Optionally deactivate report schedules. Leaves facility
    /// configs and cancelled logs in place for debug until teardown.
    /// </summary>
    public static async Task AbortAndQuiesceFacilityAsync(
        IPipelineAbortRegistry? abortRegistry,
        IDataAcquisitionServiceClient dataAcqClient,
        ICensusServiceClient censusClient,
        IReportServiceClient reportClient,
        IAutomationOutput output,
        string facilityId,
        string? reportId,
        TimeSpan abortTtl,
        CancellationToken cancellationToken = default,
        bool deactivateSchedules = true)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return;

        var errors = new List<string>();
        // True only once the abort flag is set. The report deletes below go by it.
        var pipelineAborted = false;

        if (abortRegistry != null)
        {
            try
            {
                await abortRegistry.AbortAsync(facilityId, reportId, abortTtl, cancellationToken);
                pipelineAborted = true;
                output.WriteLine($"Marked pipeline aborted for '{facilityId}'.");
            }
            catch (Exception ex)
            {
                errors.Add($"pipeline abort flag: {ex.Message}");
                output.WriteLine($"Warning: pipeline abort flag failed for '{facilityId}': {ex.Message}");
            }
        }

        try
        {
            var cancelResult = await dataAcqClient.CancelAcquisitionLogsByFilterAsync(
                new { FacilityId = facilityId },
                minAgeHours: 0,
                cancellationToken);
            EnsureApiSuccess(cancelResult, $"DA cancel leftover work for '{facilityId}'", 404);
            output.WriteLine($"Cancelled leftover DA work for '{facilityId}' (cancelled={cancelResult?.Body?.Cancelled ?? 0}).");
        }
        catch (Exception ex)
        {
            errors.Add($"DA cancel: {ex.Message}");
            output.WriteLine($"Warning: DA cancel failed for '{facilityId}': {ex.Message}");
        }

        try
        {
            var disableResult = await censusClient.DisableFacilityJobsAsync(facilityId, cancellationToken);
            EnsureApiSuccess(disableResult, $"census disable for '{facilityId}'", 404);
            output.WriteLine($"Disabled census jobs for '{facilityId}'.");
        }
        catch (Exception ex)
        {
            errors.Add($"census disable: {ex.Message}");
            output.WriteLine($"Warning: census disable failed for '{facilityId}': {ex.Message}");
        }

        if (deactivateSchedules)
        {
            try
            {
                // Reports still in progress are deleted as well, but only when the pipeline was stopped above.
                // A report deleted while in progress is stored as Canceled and cannot be restored, and without
                // the abort the listeners may still be working on it. When the abort did not succeed, the
                // Report service refuses the delete while a report is in progress and changes nothing; the
                // refusal is reported with the other errors at the end of this method.
                if (!string.IsNullOrWhiteSpace(reportId))
                {
                    var scheduleResult = await reportClient.SoftDeleteScheduleAsync(
                        reportId, cancellationToken, allowInProgress: pipelineAborted);
                    EnsureApiSuccess(scheduleResult, $"report schedule soft-delete for '{reportId}'", 404);
                }
                var reportsResult = await reportClient.SetReportsDeletedStatusForFacilityAsync(
                    facilityId, deleted: true, cancellationToken, allowInProgress: pipelineAborted);
                EnsureApiSuccess(reportsResult, $"report schedule deactivate for '{facilityId}'", 404);
                output.WriteLine($"Deactivated report schedules for '{facilityId}'.");
            }
            catch (Exception ex)
            {
                errors.Add($"report schedule deactivate: {ex.Message}");
                output.WriteLine($"Warning: report schedule deactivate failed for '{facilityId}': {ex.Message}");
            }
        }

        if (errors.Count > 0)
            throw new InvalidOperationException($"Quiesce incomplete for '{facilityId}': {string.Join("; ", errors)}");
    }

    /// <summary>
    /// Drops the facility-wide pipeline abort so a new run can publish work.
    /// A previous run's quiesce sets that flag for the abort TTL. Listeners then
    /// skip the facility, and a new scheduled report is never stored.
    /// Report-id flags stay so leftovers for the previous report are still dropped.
    /// </summary>
    public static async Task ClearFacilityAbortForNewRunAsync(
        IPipelineAbortRegistry? abortRegistry,
        string facilityId,
        CancellationToken cancellationToken = default)
    {
        if (abortRegistry == null || string.IsNullOrWhiteSpace(facilityId))
            return;

        await abortRegistry.ClearAsync(facilityId, reportId: null, cancellationToken);
    }

    /// <summary>
    /// Cancellation: stop work that is still moving, and leave FHIR resources,
    /// facility configs, and report schedules in place so the run can be investigated.
    /// </summary>
    public static async Task CleanupCancelledRunAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        ICensusServiceClient censusClient,
        IReportServiceClient reportClient,
        IPipelineAbortRegistry? abortRegistry,
        FhirDataLoader? fhirDataLoader,
        IAutomationOutput output,
        string? facilityId,
        string? reportId,
        TimeSpan abortTtl,
        CancellationToken cancellationToken = default)
    {
        // The loader is unused on purpose. A cancelled run keeps the FHIR resources it created.
        _ = fhirDataLoader;

        if (!string.IsNullOrWhiteSpace(facilityId))
        {
            try
            {
                await AbortAndQuiesceFacilityAsync(
                    abortRegistry,
                    dataAcqClient,
                    censusClient,
                    reportClient,
                    output,
                    facilityId,
                    reportId,
                    abortTtl,
                    cancellationToken,
                    deactivateSchedules: false);
            }
            catch (Exception ex)
            {
                output.WriteLine($"Warning: abort/quiesce failed during cancel cleanup: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Tears down a leftover Automation facility without expunging the whole FHIR server.
    /// Used by the leftover sweeper so old GUID facilities stop driving DA census reads.
    /// </summary>
    public static async Task CleanupLeftoverFacilityAsync(
        IFacilityServiceClient facilityClient,
        INormalizationServiceClient normalizationClient,
        IDataAcquisitionServiceClient dataAcqClient,
        IQueryDispatchServiceClient queryDispatchClient,
        ICensusServiceClient censusClient,
        IReportServiceClient reportClient,
        IPipelineAbortRegistry? abortRegistry,
        IAutomationOutput output,
        string facilityId,
        TimeSpan abortTtl,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return;

        await AbortAndQuiesceFacilityAsync(
            abortRegistry,
            dataAcqClient,
            censusClient,
            reportClient,
            output,
            facilityId,
            reportId: null,
            abortTtl,
            cancellationToken);

        var daLogs = await dataAcqClient.SoftDeleteLogsByFacilityAsync(facilityId, cancellationToken);
        EnsureApiSuccess(daLogs, $"leftover DA log soft-delete for '{facilityId}'", 404);

        var censusConfig = await censusClient.DeleteCensusConfigAsync(facilityId, cancellationToken);
        EnsureApiSuccess(censusConfig, $"leftover census config delete for '{facilityId}'", 404);

        try
        {
            await FacilitySetupHelper.CleanupFacilityAsync(
                facilityClient,
                normalizationClient,
                dataAcqClient,
                queryDispatchClient,
                output,
                facilityId);
        }
        catch (Exception ex)
        {
            output.WriteLine($"Warning: leftover facility teardown failed for '{facilityId}': {ex.Message}");
            throw;
        }

        var remaining = await facilityClient.GetAsync(facilityId, cancellationToken);
        EnsureTenantFacilityRemoved(remaining, facilityId);
    }

    /// <summary>
    /// Tenant list 204 is an empty set. 4xx/5xx must not look like "nothing to clean."
    /// </summary>
    public static Dictionary<string, string> RequireFacilityList(
        LinkApiResponse<Dictionary<string, string>> response)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Tenant facility list failed (HTTP {response.StatusCode}).");

        return response.Body ?? new Dictionary<string, string>();
    }

    /// <summary>
    /// 404/204 means the facility is gone. 5xx is unknown. 200 with IsDeleted false means teardown missed Tenant.
    /// </summary>
    public static void EnsureTenantFacilityRemoved(LinkApiResponse<FacilityModel> remaining, string facilityId)
    {
        if (remaining.StatusCode is 404 or 204)
            return;

        if (remaining.IsSuccessStatusCode && remaining.Body is { IsDeleted: true })
            return;

        if (remaining.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Tenant leftover teardown left facility '{facilityId}' in place.");

        throw new InvalidOperationException(
            $"Tenant leftover teardown could not confirm delete for '{facilityId}' (HTTP {remaining.StatusCode}).");
    }

    /// <summary>
    /// Deepest per-run history purge: optionally tear down leftover Automation facility work,
    /// soft-delete the Admin.UI report schedule when ReportId is a GUID, then delete the run snapshot.
    /// Weekly and custom-range history purge both call this so Admin reports are not left orphaned (LEGLINK-1275).
    /// </summary>
    /// <param name="teardownFacility">
    /// When true, tear down the run's GUID automation facility (weekly history purge).
    /// Custom-range history-only requests pass false so unchecked teardown is honored.
    /// </param>
    /// <param name="alreadyTornDownFacilityIds">
    /// Facilities already torn down in the same pass (custom-range with both options); skip repeating teardown.
    /// </param>
    public static async Task PurgeRunHistoryAsync(
        IFacilityServiceClient facilityClient,
        INormalizationServiceClient normalizationClient,
        IDataAcquisitionServiceClient dataAcqClient,
        IQueryDispatchServiceClient queryDispatchClient,
        ICensusServiceClient censusClient,
        IReportServiceClient reportClient,
        IPipelineAbortRegistry? abortRegistry,
        ISnapshotStore snapshotStore,
        IAutomationOutput output,
        AutomationRunSummary run,
        TimeSpan abortTtl,
        CancellationToken cancellationToken = default,
        bool teardownFacility = true,
        ISet<string>? alreadyTornDownFacilityIds = null,
        bool retainOwnedFacilities = true)
    {
        ArgumentNullException.ThrowIfNull(reportClient);
        ArgumentNullException.ThrowIfNull(snapshotStore);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(output);

        if (teardownFacility
            && IsOwnedAutomationFacilityId(run, run.FacilityId)
            && (alreadyTornDownFacilityIds is null
                || !alreadyTornDownFacilityIds.Contains(run.FacilityId)))
        {
            await CleanupLeftoverFacilityAsync(
                facilityClient,
                normalizationClient,
                dataAcqClient,
                queryDispatchClient,
                censusClient,
                reportClient,
                abortRegistry,
                output,
                run.FacilityId,
                abortTtl,
                cancellationToken);
        }

        // Report delete requires a GUID; seed/non-GUID ids have no external schedule to soft-delete.
        // allowInProgress matches Admin AbortReport: terminal Automation runs may still have New/EndOfPeriod schedules.
        if (!string.IsNullOrWhiteSpace(run.ReportId) && Guid.TryParse(run.ReportId, out _))
        {
            var scheduleResult = await reportClient.SoftDeleteScheduleAsync(
                run.ReportId,
                cancellationToken,
                allowInProgress: true);
            EnsureApiSuccess(scheduleResult, $"report schedule soft-delete for '{run.ReportId}'", 404);
        }

        if (retainOwnedFacilities)
            await snapshotStore.DeleteRunAsync(run.RunId, cancellationToken);
        else
            await snapshotStore.DeleteRunAsync(run.RunId, retainOwnedFacilities: false, cancellationToken);
    }

    public static void EnsureApiSuccess(LinkApiResponse response, string operation, params int[] allowedStatusCodes)
    {
        if (response.IsSuccessStatusCode)
            return;
        if (allowedStatusCodes.Contains(response.StatusCode))
            return;
        throw new InvalidOperationException($"{operation} failed (HTTP {response.StatusCode}).");
    }

    /// <summary>
    /// True for a GUID-shaped facility id. Shape alone never selects a five-digit
    /// NHSN organization id, so a production facility is not treated as a leftover.
    /// </summary>
    public static bool IsAutomationFacilityId(string? facilityId) =>
        Guid.TryParse(facilityId, out _);

    /// <summary>
    /// Five digits and nothing else. Automation allocates these as facility ids.
    /// A value of this shape is owned only when a run record says it created it.
    /// </summary>
    public static bool IsFiveDigitFacilityId(string? facilityId) =>
        facilityId is not null && FiveDigitFacilityIdPattern.IsMatch(facilityId);

    private static readonly Regex FiveDigitFacilityIdPattern = new(
        "^\\d{5}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// The run id is a facility when this run used that id as its facility.
    /// A five-digit <see cref="AutomationRunSummary.FacilityId"/> is torn down only
    /// when this run created it, and in that case the run id itself was never a facility.
    /// </summary>
    public static bool IsOwnedAutomationFacilityId(AutomationRunSummary run, string? facilityId)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return false;

        if (IsAutomationFacilityId(facilityId)
            && string.Equals(facilityId, run.RunId.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            // A five-digit facility replaced the run id. Do not tombstone a GUID tenant
            // that this run never created.
            if (IsFiveDigitFacilityId(run.FacilityId))
                return false;

            return true;
        }

        if (!run.AutomationCreatedFacility)
            return false;

        if (!string.Equals(facilityId, run.FacilityId, StringComparison.OrdinalIgnoreCase))
            return false;

        return IsAutomationFacilityId(facilityId) || IsFiveDigitFacilityId(facilityId);
    }

    /// <summary>
    /// Automation facilities whose matching run is terminal past <paramref name="grace"/>.
    /// A GUID with no Automation run record is not selected. A five-digit id is selected
    /// only when a run record owns it.
    /// </summary>
    public static IReadOnlyList<string> SelectQuiesceAutomationFacilities(
        IReadOnlyDictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset now,
        TimeSpan grace)
        => SelectAutomationFacilities(facilities, runs, now, grace);

    /// <summary>
    /// Automation facilities whose matching run has been terminal longer than
    /// <paramref name="retention"/>. A GUID with no Automation run record is not selected.
    /// A five-digit id is selected only when a run record owns it.
    /// </summary>
    public static IReadOnlyList<string> SelectTeardownAutomationFacilities(
        IReadOnlyDictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset now,
        TimeSpan retention)
        => SelectAutomationFacilities(facilities, runs, now, retention);

    public static IReadOnlyList<string> SelectLeftoverAutomationFacilities(
        IReadOnlyDictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset now,
        TimeSpan retention)
        => SelectTeardownAutomationFacilities(facilities, runs, now, retention);

    /// <summary>
    /// Owned facilities whose Automation run is still non-terminal but older than
    /// <paramref name="retention"/>. Daily teardown aborts these as leftover ongoing jobs.
    /// </summary>
    public static IReadOnlyList<string> SelectStaleActiveAutomationFacilities(
        IReadOnlyDictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset now,
        TimeSpan retention)
    {
        var stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in runs)
        {
            if (run.Status.IsTerminal())
                continue;

            if (now - RunTimestamp(run) < retention)
                continue;

            if (IsOwnedAutomationFacilityId(run, run.FacilityId))
                stale.Add(run.FacilityId!);
            var runId = run.RunId.ToString();
            if (IsOwnedAutomationFacilityId(run, runId))
                stale.Add(runId);
        }

        var protectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in runs)
        {
            // A run already old enough for teardown must not shield the facility.
            // Only a run still inside retention protects it.
            if (now - RunTimestamp(run) >= retention)
                continue;
            Protect(protectedIds, run);
        }

        return facilities.Keys
            .Where(id => stale.Contains(id) && !protectedIds.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<AutomationRunSummary> SelectHistoryPurgeRuns(
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset now,
        TimeSpan retention)
        => runs.Where(run => run.Status.IsTerminal() && now - RunTimestamp(run) >= retention).ToList();

    public static IReadOnlyList<AutomationRunSummary> SelectRunsFinishedInRange(
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset fromInclusiveUtc,
        DateTimeOffset toExclusiveUtc)
        => runs
            .Where(run => run.Status.IsTerminal())
            .Where(run =>
            {
                var stamp = RunTimestamp(run);
                return stamp >= fromInclusiveUtc && stamp < toExclusiveUtc;
            })
            .ToList();

    public static IReadOnlyList<string> SelectAutomationFacilitiesForRuns(
        IReadOnlyDictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        IReadOnlyList<AutomationRunSummary>? allRuns = null)
    {
        var owned = OwnedAutomationFacilityIds(runs);
        var protectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (allRuns != null)
        {
            var selected = runs.Select(run => run.RunId).ToHashSet();
            foreach (var run in allRuns)
            {
                if (selected.Contains(run.RunId))
                    continue;
                Protect(protectedIds, run);
            }
        }

        return facilities.Keys
            .Where(id => owned.Contains(id) && !protectedIds.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static DateTimeOffset RunTimestamp(AutomationRunSummary run)
        => run.FinishedAt ?? run.StartedAt ?? run.CreatedAt;

    private static IReadOnlyList<string> SelectAutomationFacilities(
        IReadOnlyDictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset now,
        TimeSpan minAge)
    {
        var protectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in runs)
        {
            if (!run.Status.IsTerminal())
            {
                Protect(protectedIds, run);
                continue;
            }

            var finished = run.FinishedAt ?? run.StartedAt ?? run.CreatedAt;
            if (now - finished < minAge)
                Protect(protectedIds, run);
        }

        var owned = OwnedAutomationFacilityIds(runs);
        return facilities.Keys
            .Where(owned.Contains)
            .Where(id => !protectedIds.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static HashSet<string> OwnedAutomationFacilityIds(IReadOnlyList<AutomationRunSummary> runs)
    {
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in runs)
        {
            if (IsOwnedAutomationFacilityId(run, run.FacilityId))
                owned.Add(run.FacilityId!);
            var runId = run.RunId.ToString();
            if (IsOwnedAutomationFacilityId(run, runId))
                owned.Add(runId);
        }

        return owned;
    }

    private static void Protect(HashSet<string> protectedIds, AutomationRunSummary run)
    {
        protectedIds.Add(run.RunId.ToString());
        if (!string.IsNullOrWhiteSpace(run.FacilityId))
            protectedIds.Add(run.FacilityId);
    }
}
