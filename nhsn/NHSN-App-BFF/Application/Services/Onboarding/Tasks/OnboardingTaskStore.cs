using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The facility and task rows the onboarding writes share: OnboardingTaskService (the task pages) and
// FacilitySettingsService (the vendor and the facility name). Both load, stamp and save the same
// rows under the same write lock, so the rules for doing it live here once.
//
// Hazards handled here:
// - Stale tabs: a write that doesn't name a task row's current RowVersion is refused with 412 before
//   Link is called. The EF concurrency token is a backstop for a writer that bypassed the lock.
// - A missing facility row is created, as Phase 1's save does: /userinfo normally provisions it, but
//   the token is valid either way.
public sealed class OnboardingTaskStore
{
    private readonly NhsnAppDbContext _dbContext;
    private readonly INhsnUserContext _userContext;
    private readonly ILogger<OnboardingTaskStore> _logger;

    public OnboardingTaskStore(NhsnAppDbContext dbContext, INhsnUserContext userContext, ILogger<OnboardingTaskStore> logger)
    {
        _dbContext = dbContext;
        _userContext = userContext;
        _logger = logger;
    }

    // The caller's facility, refusing anyone who isn't its admin. First in every write.
    public string RequireFacilityAdmin()
    {
        var facilityId = _userContext.RequireFacilityId();
        if (!_userContext.IsFacilityAdmin)
        {
            throw new FacilityAdminRequiredException(facilityId);
        }

        return facilityId;
    }

    public Task<List<OnboardingTask>> ReadRowsAsync(string facilityId, CancellationToken cancellationToken = default) =>
        _dbContext.OnboardingTasks
            .AsNoTracking()
            .Where(t => t.FacilityId == facilityId)
            .ToListAsync(cancellationToken);

    public Task<bool> IsVendorSelectedAsync(string facilityId, CancellationToken cancellationToken = default) =>
        _dbContext.Facilities
            .AsNoTracking()
            .AnyAsync(f => f.FacilityId == facilityId && f.Vendor != null, cancellationToken);

    public Task<EhrVendor?> GetVendorAsync(CancellationToken cancellationToken = default) =>
        GetVendorAsync(_userContext.RequireFacilityId(), cancellationToken);

    public Task<EhrVendor?> GetVendorAsync(string facilityId, CancellationToken cancellationToken = default) =>
        _dbContext.Facilities
            .AsNoTracking()
            .Where(f => f.FacilityId == facilityId)
            .Select(f => f.Vendor)
            .SingleOrDefaultAsync(cancellationToken);

    public Task<NhsnFacility?> FindFacilityAsync(string facilityId, CancellationToken cancellationToken = default) =>
        _dbContext.Facilities
            .AsNoTracking()
            .SingleOrDefaultAsync(f => f.FacilityId == facilityId, cancellationToken);

    // Tracked, inside the write lock.
    public async Task<(NhsnFacility Facility, List<OnboardingTask> Rows)> LoadFacilityForWriteAsync(
        string facilityId,
        CancellationToken cancellationToken = default)
    {
        var facility = await _dbContext.Facilities.SingleOrDefaultAsync(f => f.FacilityId == facilityId, cancellationToken);
        if (facility is null)
        {
            facility = new NhsnFacility { FacilityId = facilityId, CreatedBy = _userContext.ExternalUserId };
            _dbContext.Facilities.Add(facility);
        }

        var rows = await _dbContext.OnboardingTasks
            .Where(t => t.FacilityId == facilityId)
            .ToListAsync(cancellationToken);

        return (facility, rows);
    }

    // The task's row, created when it has never been saved. A version for a row that doesn't exist
    // can only come from a client that read a different database, so it is refused rather than guessed.
    public OnboardingTask GetOrCreateRow(string facilityId, OnboardingTaskKey task, List<OnboardingTask> rows, byte[]? ifMatch)
    {
        var row = rows.SingleOrDefault(r => r.TaskKey == task);
        if (row is null)
        {
            if (ifMatch is { Length: > 0 })
            {
                throw new OnboardingTaskConcurrencyException(facilityId, task);
            }

            return AddRow(facilityId, task, rows);
        }

        CheckRowVersion(facilityId, row, ifMatch);
        return row;
    }

    // Evidence actions run against saved values, so the task must have been saved at least once.
    public OnboardingTask RequireStartedRow(string facilityId, OnboardingTaskKey task, List<OnboardingTask> rows, byte[]? ifMatch)
    {
        var row = rows.SingleOrDefault(r => r.TaskKey == task)
                  ?? throw new OnboardingTaskStateException(facilityId, task, OnboardingTaskErrorCodes.TaskNotStarted,
                      OnboardingTaskStateDetails.TaskNotStarted);

        CheckRowVersion(facilityId, row, ifMatch);
        return row;
    }

    public OnboardingTask AddRow(string facilityId, OnboardingTaskKey task, List<OnboardingTask> rows)
    {
        var row = new OnboardingTask
        {
            FacilityId = facilityId,
            TaskKey = task,
            Status = OnboardingTaskStatus.InProgress,
            SchemaVersion = OnboardingTaskSave.CurrentSchemaVersion,
            WorkflowJson = OnboardingTaskWorkflowSerializer.Write(OnboardingTaskWorkflow.Empty),
            UpdatedBy = _userContext.ExternalUserId
        };
        _dbContext.OnboardingTasks.Add(row);
        rows.Add(row);
        return row;
    }

    public void StageWorkflow(OnboardingTask row, OnboardingTaskWorkflow workflow, DateTime now)
    {
        row.WorkflowJson = OnboardingTaskWorkflowSerializer.Write(workflow);
        row.SchemaVersion = OnboardingTaskSave.CurrentSchemaVersion;
        row.UpdatedOn = now;
        row.UpdatedBy = _userContext.ExternalUserId;
    }

    // Acknowledgements is append-only, so a withdrawal is a new row and the history is kept.
    public void StageAcknowledgement(
        string facilityId,
        AcknowledgementKind kind,
        string? contextId,
        bool accepted,
        string statementKey,
        DateTime now) =>
        _dbContext.Acknowledgements.Add(new Acknowledgement
        {
            FacilityId = facilityId,
            Kind = kind,
            ContextId = contextId,
            Accepted = accepted,
            StatementKey = statementKey,
            AcceptedOn = now,
            AcceptedByExternalUserId = _userContext.ExternalUserId
        });

    // A save means work is underway. Complete and CommitFailed belong to the completion fan-out and
    // are not walked backwards here, same rule as Phase 1's save.
    public void MarkStarted(NhsnFacility facility, DateTime now)
    {
        if (facility.OnboardingStatus == OnboardingStatus.NotStarted)
        {
            facility.OnboardingStatus = OnboardingStatus.InProgress;
        }

        StampModified(facility, now);
    }

    public void StampModified(NhsnFacility facility, DateTime now)
    {
        facility.LastModifiedOn = now;
        facility.LastModifiedBy = _userContext.ExternalUserId;
    }

    // At least one report whose latest accuracy acknowledgement accepts it. Only the columns needed
    // are read; the grouping runs in memory because a facility has a handful of rows.
    public async Task<bool> HasAccurateReportAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        var acknowledgements = await _dbContext.Acknowledgements
            .AsNoTracking()
            .Where(a => a.FacilityId == facilityId && a.Kind == AcknowledgementKind.ReportAccuracy && a.ContextId != null)
            .Select(a => new { a.ContextId, a.Accepted, a.AcceptedOn })
            .ToListAsync(cancellationToken);

        return acknowledgements
            .GroupBy(a => a.ContextId)
            .Any(group => group.MaxBy(a => a.AcceptedOn)!.Accepted);
    }

    // A DbUpdateConcurrencyException is only reachable if something wrote the row without the
    // facility lock; it is answered like a stale If-Match.
    public async Task SaveChangesAsync(string facilityId, OnboardingTaskKey task, CancellationToken cancellationToken = default)
    {
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _logger.LogWarning(ex, "Onboarding task {Task} for facility {FacilityId} changed during the save.", task, facilityId);
            throw new OnboardingTaskConcurrencyException(facilityId, task);
        }
    }

    // Compared explicitly, before any Link call: the EF token alone would only notice at
    // SaveChanges, after Link had already been written with stale values.
    private void CheckRowVersion(string facilityId, OnboardingTask row, byte[]? ifMatch)
    {
        if (ifMatch is null || !row.RowVersion.AsSpan().SequenceEqual(ifMatch))
        {
            throw new OnboardingTaskConcurrencyException(facilityId, row.TaskKey);
        }

        _dbContext.Entry(row).Property(r => r.RowVersion).OriginalValue = ifMatch;
    }
}
