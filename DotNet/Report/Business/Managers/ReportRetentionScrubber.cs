using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Report.Domain.Managers;

/// <summary>
/// Deletes what Report itself stores for a report in a retention cleanup.
/// See dev-docs/retention-report-participant.md.
/// </summary>
public interface IReportRetentionScrubber
{
    /// <summary>
    /// Deletes the report's files from internal storage. Safe to repeat: a report with nothing left, or one
    /// that no longer exists, deletes 0.
    /// </summary>
    /// <returns>The number of files deleted.</returns>
    /// <exception cref="ReportScrubException">
    /// The report may not be deleted, or deleting failed part way.
    /// </exception>
    Task<long> ScrubAsync(string facilityId,
                          Guid reportScheduleId,
                          RetentionMode mode,
                          CancellationToken cancellationToken = default);
}

/// <summary>
/// Deletes a report's files from internal storage, after checking that a cleanup has claimed the report.
/// </summary>
/// <remarks>
/// It only reads Report's database. The report moves to <c>Scrubbed</c> when the participants' completions
/// are applied, and a purge deletes the report's rows after that, so both modes delete the same files here.
/// </remarks>
public class ReportRetentionScrubber : IReportRetentionScrubber
{
    private readonly ReportDbContext _context;
    private readonly IInternalReportStorage _storage;
    private readonly RetentionParticipantSettings _settings;
    private readonly ILogger<ReportRetentionScrubber> _logger;

    /// <summary>
    /// Creates the scrubber.
    /// </summary>
    public ReportRetentionScrubber(ReportDbContext context,
                                   IInternalReportStorage storage,
                                   RetentionParticipantSettings settings,
                                   ILogger<ReportRetentionScrubber> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<long> ScrubAsync(string facilityId,
                                       Guid reportScheduleId,
                                       RetentionMode mode,
                                       CancellationToken cancellationToken = default)
    {
        // No IsDeleted filter: soft-deleted reports are cleaned up too.
        var schedule = await _context.ReportSchedule
            .AsNoTracking()
            .Include(r => r.ReportTypes)
            .SingleOrDefaultAsync(r => r.Id == reportScheduleId, cancellationToken);

        if (schedule is null)
        {
            _logger.LogInformation(
                "Report {ReportScheduleId} for facility {FacilityId} no longer exists; nothing to delete.",
                reportScheduleId,
                facilityId.SanitizeForLog());
            return 0;
        }

        if (!string.Equals(schedule.FacilityId, facilityId, StringComparison.OrdinalIgnoreCase))
        {
            throw new ReportScrubException("The report belongs to a different facility");
        }

        // A cleanup claims a report before it asks for the delete, so an unclaimed report was not asked
        // for by a cleanup, and its files are still in use.
        if (schedule.RetentionStatus == ReportRetentionStatus.None)
        {
            throw new ReportScrubException("The report is not pending deletion");
        }

        var prefix = _storage.ResolveReportPrefix(ReportScheduleModel.FromEntity(schedule));
        var deleted = await _storage.DeleteByPrefixAsync(prefix, _settings.BlobDeleteParallelism, cancellationToken);

        _logger.LogInformation(
            "Deleted {Count} files from internal storage for report {ReportScheduleId}, facility {FacilityId} " +
            "({Mode}).",
            deleted,
            reportScheduleId,
            schedule.FacilityId.SanitizeForLog(),
            mode);

        return deleted;
    }
}
