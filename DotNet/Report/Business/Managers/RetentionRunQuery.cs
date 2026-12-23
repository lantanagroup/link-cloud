using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Report.Domain.Managers;

/// <summary>
/// Reads the retention cleanup history as runs. See dev-docs/retention-check.md.
/// </summary>
public interface IRetentionRunQuery
{
    /// <summary>
    /// The oldest scheduled or manual cleanup's run that still waits for a configured participant to reply, or null
    /// when there is none.
    /// </summary>
    Task<ActiveRetentionRun?> FindActiveAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of runs, newest first.
    /// </summary>
    Task<PagedConfigModel<RetentionRunModel>> SearchAsync(int pageSize,
                                                          int pageNumber,
                                                          CancellationToken cancellationToken = default);

    /// <summary>
    /// The run with its cleanups and what each service answered, or null when there is no such run.
    /// </summary>
    Task<RetentionRunDetailModel?> FindAsync(Guid runId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads retention runs. A run is not stored on its own; it is the cleanups that share a run id.
/// </summary>
public class RetentionRunQuery : IRetentionRunQuery
{
    private readonly ReportDbContext _context;
    private readonly RetentionParticipants _participants;

    /// <summary>
    /// Creates the query.
    /// </summary>
    public RetentionRunQuery(ReportDbContext context, RetentionParticipants participants)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _participants = participants ?? throw new ArgumentNullException(nameof(participants));
    }

    /// <inheritdoc />
    public async Task<ActiveRetentionRun?> FindActiveAsync(CancellationToken cancellationToken = default)
    {
        var (everyService, expectedServices) = ExpectedServices();

        // A cleanup turns Partial or Failed at its first failure while other services still work, so the pending
        // results decide. Only Completed rules them out.
        return await _context.RetentionCleanup
            .AsNoTracking()
            .Where(c => c.InitiatedBy != RetentionInitiatedBy.SingleReport)
            .Where(c => c.Status != RetentionCleanupStatus.Completed)
            .Where(c => c.Participants
                .Where(p => everyService || expectedServices.Contains(p.ServiceName))
                .Any(p => p.Results.Any(r => r.Status == RetentionCleanupResultStatus.Pending)))
            .OrderBy(c => c.InitiatedDateTime)
            .ThenBy(c => c.Id)
            .Select(c => new ActiveRetentionRun(c.RunId,
                                                _context.RetentionCleanup
                                                    .Where(other => other.RunId == c.RunId)
                                                    .Min(other => other.InitiatedDateTime)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<PagedConfigModel<RetentionRunModel>> SearchAsync(int pageSize,
                                                                       int pageNumber,
                                                                       CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);

        var runs = _context.RetentionCleanup
            .AsNoTracking()
            .GroupBy(c => c.RunId)
            .Select(g => new { RunId = g.Key, Started = g.Min(c => c.InitiatedDateTime) });

        var totalCount = await runs.LongCountAsync(cancellationToken);
        var metadata = new PaginationMetadata(pageSize, pageNumber, totalCount);

        // Computed as long: a huge page number would overflow int and become a negative offset.
        var offset = (pageNumber - 1L) * pageSize;
        if (offset >= totalCount)
        {
            return new PagedConfigModel<RetentionRunModel>([], metadata);
        }

        var runIds = await runs
            .OrderByDescending(r => r.Started)
            .ThenBy(r => r.RunId)
            .Skip((int)offset)
            .Take(pageSize)
            .Select(r => r.RunId)
            .ToListAsync(cancellationToken);

        var cleanups = await LoadCleanupsAsync(runIds, cancellationToken);
        var records = runIds
            .Select(id => BuildRun(id, cleanups[id].ToList()))
            .ToList();

        return new PagedConfigModel<RetentionRunModel>(records, metadata);
    }

    /// <inheritdoc />
    public async Task<RetentionRunDetailModel?> FindAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        var cleanups = (await LoadCleanupsAsync([runId], cancellationToken))[runId].ToList();
        if (cleanups.Count == 0)
        {
            return null;
        }

        var services = await LoadServicesAsync(runId, cancellationToken);
        var run = BuildRun(runId, cleanups);

        return new RetentionRunDetailModel
        {
            RunId = run.RunId,
            InitiatedBy = run.InitiatedBy,
            InitiatedByUserName = run.InitiatedByUserName,
            Window = run.Window,
            CutoffDateTime = run.CutoffDateTime,
            Status = run.Status,
            IsActive = run.IsActive,
            StartedDateTime = run.StartedDateTime,
            CompletedDateTime = run.CompletedDateTime,
            ReportCount = run.ReportCount,
            Cleanups = cleanups
                .Select(c => new RetentionRunCleanupModel
                {
                    RetentionCleanupId = c.Id,
                    Status = c.Status,
                    IsActive = c.IsActive,
                    FailureReason = c.FailureReason,
                    InitiatedDateTime = c.InitiatedDateTime,
                    CompletedDateTime = c.CompletedDateTime,
                    ReportCount = c.ReportCount,
                    Services = services[c.Id].ToList()
                })
                .ToList()
        };
    }

    private async Task<ILookup<Guid, CleanupRow>> LoadCleanupsAsync(List<Guid> runIds,
                                                                    CancellationToken cancellationToken)
    {
        var (everyService, expectedServices) = ExpectedServices();

        // One query, so that a reply saved meanwhile cannot leave a cleanup's status and its results disagreeing.
        var cleanups = await _context.RetentionCleanup
            .AsNoTracking()
            .Where(c => runIds.Contains(c.RunId))
            .OrderBy(c => c.InitiatedDateTime)
            .ThenBy(c => c.Id)
            .Select(c => new
            {
                Cleanup = c,
                ReportCount = c.Reports.Count,
                Window = c.Reports
                    .OrderBy(r => r.Id)
                    .Select(r => new { r.RetentionWindowUnit, r.RetentionWindowCount })
                    .FirstOrDefault(),
                HasPending = c.Participants
                    .Any(p => p.Results.Any(r => r.Status == RetentionCleanupResultStatus.Pending)),
                HasCompleted = c.Participants
                    .Any(p => p.Results.Any(r => r.Status == RetentionCleanupResultStatus.Completed)),
                HasFailed = c.Participants
                    .Any(p => p.Results.Any(r => r.Status == RetentionCleanupResultStatus.Failed)),
                IsActive = c.Participants
                    .Where(p => everyService || expectedServices.Contains(p.ServiceName))
                    .Any(p => p.Results.Any(r => r.Status == RetentionCleanupResultStatus.Pending))
            })
            .ToListAsync(cancellationToken);

        return cleanups
            .Select(c => new CleanupRow(c.Cleanup.Id,
                                        c.Cleanup.RunId,
                                        c.Cleanup.InitiatedBy,
                                        c.Cleanup.InitiatedByUserName,
                                        c.Cleanup.InitiatedDateTime,
                                        c.Cleanup.CutoffDateTime,
                                        c.Cleanup.Status,
                                        c.Cleanup.FailureReason,
                                        c.Cleanup.CompletedDateTime,
                                        c.ReportCount,
                                        FormatWindow(c.Window?.RetentionWindowUnit, c.Window?.RetentionWindowCount),
                                        StatusesPresent(c.HasPending, c.HasCompleted, c.HasFailed),
                                        c.IsActive))
            .ToLookup(c => c.RunId);
    }

    private async Task<ILookup<Guid, RetentionRunServiceModel>> LoadServicesAsync(Guid runId,
                                                                                  CancellationToken cancellationToken)
    {
        var (everyService, expectedServices) = ExpectedServices();

        var participants = await _context.RetentionCleanupParticipant
            .AsNoTracking()
            .Where(p => p.RetentionCleanup.RunId == runId)
            .OrderBy(p => p.ServiceName)
            .Select(p => new
            {
                p.Id,
                p.RetentionCleanupId,
                p.ServiceName,
                p.Scope,
                IsExpected = everyService || expectedServices.Contains(p.ServiceName),
                Pending = p.Results.Count(r => r.Status == RetentionCleanupResultStatus.Pending),
                Completed = p.Results.Count(r => r.Status == RetentionCleanupResultStatus.Completed),
                Failed = p.Results.Count(r => r.Status == RetentionCleanupResultStatus.Failed),
                RecordsAffected = p.Results.Sum(r => r.RecordsAffected ?? 0),
                LastCompleted = p.Results.Max(r => r.CompletedDateTime)
            })
            .ToListAsync(cancellationToken);

        var failures = (await _context.RetentionCleanupResult
                .AsNoTracking()
                .Where(r => r.RetentionCleanupParticipant.RetentionCleanup.RunId == runId)
                .Where(r => r.Status == RetentionCleanupResultStatus.Failed)
                .OrderBy(r => r.RetentionCleanupReportId)
                .Select(r => new
                {
                    r.RetentionCleanupParticipantId,
                    ReportScheduleId = (Guid?)r.RetentionCleanupReport.ReportScheduleId,
                    r.RetentionCleanupReport.FacilityId,
                    r.ErrorMessage
                })
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.RetentionCleanupParticipantId,
                      r => new RetentionRunFailureModel(r.ReportScheduleId, r.FacilityId, r.ErrorMessage));

        return participants
            .ToLookup(p => p.RetentionCleanupId,
                      p => new RetentionRunServiceModel
                      {
                          ServiceName = p.ServiceName,
                          Scope = p.Scope,
                          Status = RetentionCleanupRules.CalculateStatus(
                              StatusesPresent(p.Pending > 0, p.Completed > 0, p.Failed > 0)),
                          IsActive = p.IsExpected && p.Pending > 0,
                          PendingCount = p.Pending,
                          CompletedCount = p.Completed,
                          FailedCount = p.Failed,
                          RecordsAffected = p.RecordsAffected,
                          CompletedDateTime = p.Pending > 0 ? null : p.LastCompleted,
                          Failures = failures[p.Id].ToList()
                      });
    }

    // A cleanup keeps the participants it was created with, so one that has left the configuration may never reply. An
    // invalid list names nobody, and must not make every cleanup look finished.
    private (bool EveryService, List<string> ExpectedServices) ExpectedServices()
    {
        var names = _participants.Participants
            .Select(p => p.ServiceName)
            .ToList();

        return (!_participants.IsValid, names);
    }

    private static RetentionRunModel BuildRun(Guid runId, List<CleanupRow> cleanups)
    {
        var first = cleanups[0];

        // A cleanup that asked no service has no results. It can only have been recorded Failed.
        var statuses = cleanups
            .SelectMany(c => c.ResultStatuses.Count > 0 ? c.ResultStatuses : [RetentionCleanupResultStatus.Failed])
            .ToList();

        return new RetentionRunModel
        {
            RunId = runId,
            InitiatedBy = first.InitiatedBy,
            InitiatedByUserName = first.InitiatedByUserName,
            Window = first.Window,
            CutoffDateTime = first.CutoffDateTime,
            Status = RetentionCleanupRules.CalculateStatus(statuses),
            IsActive = cleanups.Any(c => c.IsActive),
            StartedDateTime = first.InitiatedDateTime,
            CompletedDateTime = cleanups.All(c => c.CompletedDateTime.HasValue)
                ? cleanups.Max(c => c.CompletedDateTime)
                : null,
            ReportCount = cleanups.Sum(c => c.ReportCount)
        };
    }

    private static List<RetentionCleanupResultStatus> StatusesPresent(bool pending, bool completed, bool failed)
    {
        var statuses = new List<RetentionCleanupResultStatus>();

        if (pending)
        {
            statuses.Add(RetentionCleanupResultStatus.Pending);
        }

        if (completed)
        {
            statuses.Add(RetentionCleanupResultStatus.Completed);
        }

        if (failed)
        {
            statuses.Add(RetentionCleanupResultStatus.Failed);
        }

        return statuses;
    }

    private static string? FormatWindow(RetentionWindowUnit? unit, int? count)
    {
        if (unit is null || count is null)
        {
            return null;
        }

        return RetentionWindowParser.Format(new RetentionWindow { Unit = unit.Value, Count = count.Value });
    }

    private sealed record CleanupRow(Guid Id,
                                     Guid RunId,
                                     RetentionInitiatedBy InitiatedBy,
                                     string InitiatedByUserName,
                                     DateTimeOffset InitiatedDateTime,
                                     DateTimeOffset CutoffDateTime,
                                     RetentionCleanupStatus Status,
                                     string? FailureReason,
                                     DateTimeOffset? CompletedDateTime,
                                     int ReportCount,
                                     string? Window,
                                     IReadOnlyList<RetentionCleanupResultStatus> ResultStatuses,
                                     bool IsActive);
}
