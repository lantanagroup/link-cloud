using System.Text.Json;
using System.Text.Json.Nodes;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Acknowledgements;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The Phase 2 task endpoints. Every write runs the same way: take the facility write lock, load every
// task row for the facility, check If-Match against the row's RowVersion before anything leaves the
// BFF, do the work (Link write, evidence call), stage the row changes, save, and commit. Anything
// that throws before CommitAsync rolls the whole save back, so a failed Link write leaves every row
// exactly as it was and a retry is safe. Loading, stamping and saving the rows is OnboardingTaskStore's;
// what a reset withdraws beyond the rows is OnboardingResetEffects'.
//
// Hazards handled here rather than in the static rules:
// - Evidence actions change the row (WorkflowJson), so they take If-Match and return the new
//   RowVersion like a save; otherwise the auto-save that follows them would always lose the race.
// - Availability is enforced, not just displayed: a task whose prerequisites aren't Complete refuses
//   saves and actions with 409, so the dashboard can never disagree with what the server allows.
// - The EHR vendor and facility name belong to the facility, not to a task: FacilitySettingsService
//   is their only writer, and a Facility Details save takes them from the facility row.
// - Facility Details is what creates the facility in Tenant, so the measure enrollment and query plan
//   (which need that facility) are provisioned right after its Link write.
public sealed class OnboardingTaskService : IOnboardingTaskService
{
    private readonly OnboardingTaskStore _store;
    private readonly OnboardingResetEffects _resetEffects;
    private readonly INhsnUserContext _userContext;
    private readonly IFacilityWriteLock _writeLock;
    private readonly IReadOnlyDictionary<OnboardingTaskKey, IOnboardingTaskHandler> _handlers;
    private readonly IFacilityAdministrationService _facilityAdministrationService;
    private readonly IPatientListGateway _patientListGateway;
    private readonly ICensusSnapshotService _censusSnapshots;
    private readonly IReportGateway _reportGateway;
    private readonly IFacilityProvisioningService _provisioningService;
    private readonly ICernerCensusValidator _cernerCensus;
    private readonly ILogger<OnboardingTaskService> _logger;

    public OnboardingTaskService(
        OnboardingTaskStore store,
        OnboardingResetEffects resetEffects,
        INhsnUserContext userContext,
        IFacilityWriteLock writeLock,
        IEnumerable<IOnboardingTaskHandler> handlers,
        IFacilityAdministrationService facilityAdministrationService,
        IPatientListGateway patientListGateway,
        ICensusSnapshotService censusSnapshots,
        IReportGateway reportGateway,
        IFacilityProvisioningService provisioningService,
        ICernerCensusValidator cernerCensus,
        ILogger<OnboardingTaskService> logger)
    {
        _store = store;
        _resetEffects = resetEffects;
        _userContext = userContext;
        _writeLock = writeLock;
        _handlers = handlers.ToDictionary(handler => handler.Key);
        _facilityAdministrationService = facilityAdministrationService;
        _patientListGateway = patientListGateway;
        _censusSnapshots = censusSnapshots;
        _reportGateway = reportGateway;
        _provisioningService = provisioningService;
        _cernerCensus = cernerCensus;
        _logger = logger;
    }

    public async Task<OnboardingTasksResponse> GetTasksAsync(CancellationToken cancellationToken = default)
    {
        var (_, _, states) = await ReadStatesAsync(cancellationToken);
        return new OnboardingTasksResponse { Tasks = states };
    }

    public async Task<OnboardingTaskDetail> GetTaskAsync(OnboardingTaskKey task, CancellationToken cancellationToken = default)
    {
        var (facilityId, rows, states) = await ReadStatesAsync(cancellationToken);
        return await DetailAsync(facilityId, rows, states.Single(s => s.Key == task), linkFailureLeavesValuesEmpty: false, cancellationToken);
    }

    public async Task<OnboardingTaskDetailsResponse> GetTaskDetailsAsync(CancellationToken cancellationToken = default)
    {
        var (facilityId, rows, states) = await ReadStatesAsync(cancellationToken);

        var details = new List<OnboardingTaskDetail>();
        foreach (var state in states.Where(s => s.Status != TaskDisplayStatus.NotAvailable && _handlers.ContainsKey(s.Key)))
        {
            details.Add(await DetailAsync(facilityId, rows, state, linkFailureLeavesValuesEmpty: true, cancellationToken));
        }

        return new OnboardingTaskDetailsResponse { Tasks = details };
    }

    private async Task<(string FacilityId, List<OnboardingTask> Rows, IReadOnlyList<OnboardingTaskState> States)> ReadStatesAsync(
        CancellationToken cancellationToken)
    {
        var facilityId = _userContext.RequireFacilityId();
        var rows = await _store.ReadRowsAsync(facilityId, cancellationToken);
        var vendorSelected = await _store.IsVendorSelectedAsync(facilityId, cancellationToken);

        return (facilityId, rows, OnboardingTaskGraph.DeriveStatus(rows, vendorSelected));
    }

    private async Task<OnboardingTaskDetail> DetailAsync(
        string facilityId,
        List<OnboardingTask> rows,
        OnboardingTaskState state,
        bool linkFailureLeavesValuesEmpty,
        CancellationToken cancellationToken)
    {
        var task = state.Key;
        var row = rows.SingleOrDefault(r => r.TaskKey == task);
        var workflow = ReadWorkflow(row, facilityId, task);

        JsonElement? values = null;
        if (_handlers.TryGetValue(task, out var handler))
        {
            // DraftJson while incomplete; otherwise Link holds the values, including for a task that
            // has never been saved (Phase 1 data, or Tenant's time zone).
            try
            {
                var evaluation = row?.DraftJson is { } draftJson
                    ? OnboardingTaskFacilityFields.EvaluateDraft(handler, draftJson, task == OnboardingTaskKey.Poi ? await _store.GetVendorAsync(facilityId, cancellationToken) : null)
                    : await handler.ReadFromLinkAsync(facilityId, workflow, cancellationToken);
                values = evaluation.ValuesJson;
            }
            catch (LinkServiceException ex) when (linkFailureLeavesValuesEmpty)
            {
                _logger.LogWarning(ex,
                    "Values of onboarding task {Task} unavailable for facility {FacilityId}. Status={StatusCode}; DownstreamTraceId={TraceId}.",
                    task, facilityId, ex.StatusCode, ex.TraceId ?? "none");
            }
        }

        if (task == OnboardingTaskKey.Facility && values is { } stored &&
            await _store.FindFacilityAsync(facilityId, cancellationToken) is { } facility)
        {
            values = OnboardingTaskFacilityFields.WithFacilityFields(stored, facility);
        }

        return new OnboardingTaskDetail
        {
            Key = task,
            Status = state.Status,
            RecheckReason = state.RecheckReason,
            RowVersion = row is null ? null : Convert.ToBase64String(row.RowVersion),
            DataHash = row?.DataHash,
            Values = values,
            Evidence = OnboardingTaskEvidence.Summarize(workflow, row?.DataHash)
        };
    }

    public async Task<TaskSaved> SaveTaskAsync(OnboardingTaskKey task, JsonElement values, byte[]? ifMatch, CancellationToken cancellationToken = default)
    {
        var facilityId = _store.RequireFacilityAdmin();
        var handler = RequireAutoSavedHandler(facilityId, task);

        // Invalid -> 422 before the lock is even taken: nothing is saved and Link is not called.
        var evaluation = handler.Evaluate(task == OnboardingTaskKey.Poi
            ? OnboardingTaskFacilityFields.WithVendor(values, await _store.GetVendorAsync(facilityId, cancellationToken))
            : values);
        if (evaluation.IsInvalid)
        {
            throw new OnboardingTaskValidationException(task, evaluation.Errors);
        }

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await LoadForWriteAsync(facilityId, task, cancellationToken);
        var row = _store.GetOrCreateRow(facilityId, task, rows, ifMatch);

        // Facility Details writes the vendor and name to Tenant when it completes, but both are the
        // facility's (SelectVendorAsync, RenameFacilityAsync), so whatever the request held is
        // replaced with them.
        if (task == OnboardingTaskKey.Facility)
        {
            evaluation = handler.Evaluate(OnboardingTaskFacilityFields.WithFacilityFields(values, facility));
        }
        else if (task == OnboardingTaskKey.Poi)
        {
            evaluation = handler.Evaluate(OnboardingTaskFacilityFields.WithVendor(values, facility.Vendor));
        }

        var workflow = handler.CaptureWorkflowFields(evaluation, ReadWorkflow(row, facilityId, task));
        if (evaluation.Values is ServerTaskValues server &&
            workflow.ConnectionTest is { Url: { } testedUrl } test &&
            testedUrl == server.FhirServerBaseUrl?.Trim())
        {
            workflow = workflow with { ConnectionTest = test with { DataHash = evaluation.DataHash } };
        }

        var isComplete = evaluation.IsComplete && OnboardingTaskEvidence.IsCurrent(task, workflow, evaluation.DataHash);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete, evaluation.DataHash,
            await MrnSamplesFromCensusAsync(row, evaluation.DataHash, cancellationToken));

        // The reset side effects read Link (report ids), so they are staged before the Link write: a
        // failed read then leaves the owning service untouched.
        var now = DateTime.UtcNow;
        OnboardingTaskSave.Apply(plan, row, rows, evaluation.DraftJson, OnboardingTaskWorkflowSerializer.Write(workflow),
            _userContext.ExternalUserId, now);
        await _resetEffects.StageAsync(facilityId, plan.ResetTasks, now, cancellationToken);
        _store.MarkStarted(facility, now);

        // Complete -> write the owning Link service, last before the commit. If it throws, the staged
        // changes are never saved and the transaction rolls back on dispose.
        if (plan.WriteToLink)
        {
            await handler.WriteToLinkAsync(facilityId, evaluation, cancellationToken);

            if (task == OnboardingTaskKey.Facility)
            {
                await _provisioningService.ProvisionAsync(facilityId, facility.Vendor, cancellationToken);
            }
        }

        await _store.SaveChangesAsync(facilityId, task, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "Saved onboarding task {Task} for facility {FacilityId}: Status={Status}; LinkWritten={LinkWritten}; Reset={ResetTasks}.",
            task, facilityId, row.Status, plan.WriteToLink, string.Join(",", plan.ResetTasks));

        return Saved(row, rows, facility);
    }

    public async Task<ConnectionTestResponse> TestServerConnectionAsync(byte[]? ifMatch, CancellationToken cancellationToken = default)
    {
        const OnboardingTaskKey task = OnboardingTaskKey.Server;
        var facilityId = _store.RequireFacilityAdmin();

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await LoadForWriteAsync(facilityId, task, cancellationToken);
        var row = _store.RequireStartedRow(facilityId, task, rows, ifMatch);
        var workflow = ReadWorkflow(row, facilityId, task);
        var evaluation = await SavedValuesAsync(facilityId, row, workflow, facility.Vendor, cancellationToken);

        var url = (evaluation.Values as ServerTaskValues)?.FhirServerBaseUrl?.Trim();
        if (evaluation.IsInvalid || string.IsNullOrEmpty(url))
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.ConnectionDetailsRequired,
                OnboardingTaskStateDetails.ConnectionDetailsRequired);
        }

        var result = await _facilityAdministrationService.TestFhirConnectionAsync(url, cancellationToken);

        // Stored with the tested URL, so the evidence stops counting once the URL changes.
        var now = DateTime.UtcNow;
        workflow = workflow with
        {
            ConnectionTest = new ConnectionTestEvidence { Success = result.Success, Detail = result.Detail, Url = url, DataHash = evaluation.DataHash, TestedOn = now }
        };
        _store.StageWorkflow(row, workflow, now);

        await _store.SaveChangesAsync(facilityId, task, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation("Connection test for facility {FacilityId}: Success={Success}.", facilityId, result.Success);

        var saved = Saved(row, rows, facility);
        return new ConnectionTestResponse { RowVersion = saved.RowVersion, DataHash = saved.DataHash, Tasks = saved.Tasks, Result = result };
    }

    public async Task<CensusPullResponse> PullCensusAsync(byte[]? ifMatch, CancellationToken cancellationToken = default)
    {
        const OnboardingTaskKey task = OnboardingTaskKey.Poi;
        var facilityId = _store.RequireFacilityAdmin();

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await LoadForWriteAsync(facilityId, task, cancellationToken);
        var row = _store.RequireStartedRow(facilityId, task, rows, ifMatch);
        var workflow = ReadWorkflow(row, facilityId, task);
        var evaluation = await SavedValuesAsync(facilityId, row, workflow, facility.Vendor, cancellationToken);

        var listIds = !evaluation.IsInvalid && evaluation.Values is PoiTaskValues values
            ? PoiTaskHandler.CompleteListIds(values)
            : null;
        if (listIds is null)
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.CensusListsIncomplete,
                OnboardingTaskStateDetails.CensusListsIncomplete);
        }

        // Data Acquisition reads only the lists it has configured, so the ids go there before the pull.
        await _patientListGateway.SaveConfigurationAsync(facilityId, listIds, cancellationToken);

        var pull = await _censusSnapshots.PullAsync(facilityId, cancellationToken);
        var allListsFound = pull.AllListsFound;
        var failedListKey = pull.FailedListKey;

        var now = DateTime.UtcNow;
        workflow = workflow with
        {
            CensusPull = new CensusPullEvidence
            {
                AllListsFound = allListsFound,
                FailedListKey = failedListKey,
                DataHash = evaluation.DataHash,
                PulledOn = now
            },

            // A review answers one pull; a new pull needs a new review.
            CensusReview = null
        };
        _store.StageWorkflow(row, workflow, now);

        await _store.SaveChangesAsync(facilityId, task, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation("Census pull for facility {FacilityId}: AllListsFound={AllListsFound}.", facilityId, allListsFound);

        var saved = Saved(row, rows, facility);
        return new CensusPullResponse
        {
            RowVersion = saved.RowVersion,
            DataHash = saved.DataHash,
            Tasks = saved.Tasks,
            AllListsFound = allListsFound,
            FailedListKey = failedListKey,
            Lists = pull.Lists
        };
    }

    public async Task<CernerCensusResponse> ValidateCernerCensusAsync(SftpCredentialsRequest credentials, byte[]? ifMatch, CancellationToken cancellationToken = default)
    {
        const OnboardingTaskKey task = OnboardingTaskKey.Poi;
        var facilityId = _store.RequireFacilityAdmin();

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await LoadForWriteAsync(facilityId, task, cancellationToken);
        var row = _store.RequireStartedRow(facilityId, task, rows, ifMatch);
        var workflow = ReadWorkflow(row, facilityId, task);
        var evaluation = await SavedValuesAsync(facilityId, row, workflow, facility.Vendor, cancellationToken);

        if (evaluation.IsInvalid || evaluation.Values is not PoiTaskValues { Vendor: EhrVendor.Cerner, SftpHost: not null, SftpPort: not null } values)
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.SftpLocationIncomplete,
                OnboardingTaskStateDetails.SftpLocationIncomplete);
        }

        var outcome = await _cernerCensus.ValidateAsync(facilityId, values, credentials, cancellationToken);

        var now = DateTime.UtcNow;
        workflow = workflow with
        {
            CensusPull = new CensusPullEvidence
            {
                AllListsFound = outcome.AllFilesRead,
                DataHash = evaluation.DataHash,
                PulledOn = now,
                FileCount = outcome.Files.Count,
                PatientCount = outcome.Files.Sum(file => file.PatientCount),
                UsernameHash = outcome.UsernameHash
            },
            CensusReview = null
        };
        _store.StageWorkflow(row, workflow, now);

        await _store.SaveChangesAsync(facilityId, task, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation("Cerner census validation for facility {FacilityId}: Success={Success}, AllFilesRead={AllFilesRead}.",
            facilityId, outcome.Result.Success, outcome.AllFilesRead);

        var saved = Saved(row, rows, facility);
        return new CernerCensusResponse
        {
            RowVersion = saved.RowVersion,
            DataHash = saved.DataHash,
            Tasks = saved.Tasks,
            Result = outcome.Result,
            AllFilesRead = outcome.AllFilesRead,
            Files = outcome.Files
        };
    }

    public async Task<TaskSaved> ReviewCensusAsync(CensusReviewAnswer answer, string? usernameHash, byte[]? ifMatch, CancellationToken cancellationToken = default)
    {
        const OnboardingTaskKey task = OnboardingTaskKey.Poi;
        var facilityId = _store.RequireFacilityAdmin();

        TaskValidation.ThrowInvalidOptionException(task, OnboardingTaskErrorCodes.AnswerField, answer);

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await LoadForWriteAsync(facilityId, task, cancellationToken);
        var row = _store.RequireStartedRow(facilityId, task, rows, ifMatch);
        var workflow = ReadWorkflow(row, facilityId, task);

        if (workflow.CensusPull is not { AllListsFound: true } pull || !OnboardingTaskEvidence.IsPullForUsername(pull, usernameHash))
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.CensusPullRequired,
                OnboardingTaskStateDetails.CensusPullRequired);
        }

        var now = DateTime.UtcNow;

        // The review answers that pull, so it carries the pull's hash.
        workflow = workflow with
        {
            CensusReview = new CensusReviewEvidence { Answer = answer, DataHash = pull.DataHash, ReviewedOn = now }
        };
        _store.StageWorkflow(row, workflow, now);
        _store.StageAcknowledgement(facilityId, AcknowledgementKind.CensusAccuracy, contextId: null,
            accepted: answer == CensusReviewAnswer.Valid, AcknowledgementStatementKeys.CensusAccuracy, now);

        await _store.SaveChangesAsync(facilityId, task, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation("Census review for facility {FacilityId}: Answer={Answer}.", facilityId, answer);

        return Saved(row, rows, facility);
    }

    public async Task<TaskSaved> CompleteTaskAsync(OnboardingTaskKey task, CancellationToken cancellationToken = default)
    {
        var facilityId = _store.RequireFacilityAdmin();
        if (OnboardingTaskGraph.IsAutoSaved(task))
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.TaskCompletesBySave,
                OnboardingTaskStateDetails.TaskCompletesBySave);
        }

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await LoadForWriteAsync(facilityId, task, cancellationToken);

        if (task == OnboardingTaskKey.Test && !await HasAnyReportAsync(facilityId, cancellationToken))
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.ReportRequired,
                OnboardingTaskStateDetails.ReportRequired);
        }

        if (task == OnboardingTaskKey.Status && !await _store.HasAccurateReportAsync(facilityId, cancellationToken))
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.AccurateReportRequired,
                OnboardingTaskStateDetails.AccurateReportRequired);
        }

        var now = DateTime.UtcNow;
        var row = rows.SingleOrDefault(r => r.TaskKey == task) ?? _store.AddRow(facilityId, task, rows);
        row.Status = OnboardingTaskStatus.Complete;
        row.RecheckReason = null;
        row.SchemaVersion = OnboardingTaskSave.CurrentSchemaVersion;
        row.UpdatedOn = now;
        row.UpdatedBy = _userContext.ExternalUserId;
        _store.MarkStarted(facility, now);

        await _store.SaveChangesAsync(facilityId, task, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation("Completed onboarding task {Task} for facility {FacilityId}.", task, facilityId);

        return Saved(row, rows, facility);
    }

    private IOnboardingTaskHandler RequireAutoSavedHandler(string facilityId, OnboardingTaskKey task) =>
        _handlers.TryGetValue(task, out var handler)
            ? handler
            : throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.TaskNotEditable,
                OnboardingTaskStateDetails.TaskNotEditable);

    // As LoadFacilityForWriteAsync, refusing a task whose prerequisites aren't Complete.
    private async Task<(NhsnFacility Facility, List<OnboardingTask> Rows)> LoadForWriteAsync(
        string facilityId,
        OnboardingTaskKey task,
        CancellationToken cancellationToken)
    {
        var (facility, rows) = await _store.LoadFacilityForWriteAsync(facilityId, cancellationToken);

        var complete = OnboardingTaskGraph.CompleteTasks(rows);
        if (!OnboardingTaskGraph.IsAvailable(task, complete, facility.Vendor is not null))
        {
            throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.TaskNotAvailable,
                OnboardingTaskStateDetails.TaskNotAvailable);
        }

        return (facility, rows);
    }

    private OnboardingTaskWorkflow ReadWorkflow(OnboardingTask? row, string facilityId, OnboardingTaskKey task) =>
        OnboardingTaskWorkflowSerializer.Read(row?.WorkflowJson, _logger, facilityId, task);

    private async Task<TaskEvaluation> SavedValuesAsync(
        string facilityId,
        OnboardingTask row,
        OnboardingTaskWorkflow workflow,
        EhrVendor? vendor,
        CancellationToken cancellationToken)
    {
        var handler = RequireAutoSavedHandler(facilityId, row.TaskKey);
        return row.DraftJson is { } draftJson
            ? OnboardingTaskFacilityFields.EvaluateDraft(handler, draftJson, vendor)
            : await handler.ReadFromLinkAsync(facilityId, workflow, cancellationToken);
    }

    // Only consulted when this save can actually reset MRN Rules, so most saves skip the read.
    private async Task<bool> MrnSamplesFromCensusAsync(OnboardingTask row, string dataHash, CancellationToken cancellationToken)
    {
        var canReset = row.Status == OnboardingTaskStatus.Complete &&
                       row.DataHash != dataHash &&
                       OnboardingTaskGraph.CanReset(row.TaskKey, OnboardingTaskKey.Mrn);
        if (!canReset)
        {
            return true;
        }

        return await _resetEffects.MrnSamplesFromCensusAsync(cancellationToken);
    }

    private async Task<bool> HasAnyReportAsync(string facilityId, CancellationToken cancellationToken)
    {
        var reports = await _reportGateway.ListReportsAsync(facilityId, 1, 1, cancellationToken);
        return reports.Items.Count > 0;
    }

    private static TaskSaved Saved(OnboardingTask row, IEnumerable<OnboardingTask> rows, NhsnFacility facility) => new()
    {
        RowVersion = Convert.ToBase64String(row.RowVersion),
        DataHash = row.DataHash,
        Tasks = OnboardingTaskGraph.DeriveStatus(rows, facility.Vendor is not null)
    };
}
