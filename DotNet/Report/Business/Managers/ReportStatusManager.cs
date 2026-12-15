using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Report.Domain.Managers;

public interface IReportStatusManager
{
    Task UpdateReportEntryStatusAsync(ReportStatusUpdatedValue statusUpdate, CancellationToken cancellationToken);
}

public class ReportStatusManager(ReportDbContext dbContext, IReportScheduledManager reportScheduledManager) : IReportStatusManager
{
    private static readonly PatientReportingStatus[] ActiveStagesInOrder =
    [
        PatientReportingStatus.PatientIdentified,
        PatientReportingStatus.InitialAcquisition,
        PatientReportingStatus.InitialNormalization,
        PatientReportingStatus.InitialEvaluation,
        PatientReportingStatus.SupplementalAcquisition,
        PatientReportingStatus.SupplementalNormalization,
        PatientReportingStatus.SupplementalEvaluation,
        PatientReportingStatus.Validation,
        PatientReportingStatus.Submission
    ];

    private static readonly Dictionary<PatientReportingStatus, PatientReportingStatus[]> AllowedCurrentStages =
        ActiveStagesInOrder.Select((stage, index) => (Stage: stage, Allowed: ActiveStagesInOrder[..(index + 1)]))
            .ToDictionary(entry => entry.Stage, entry => entry.Allowed);

    public async Task UpdateReportEntryStatusAsync(ReportStatusUpdatedValue statusUpdate, CancellationToken cancellationToken)
    {
        if (statusUpdate is null ||
            !Guid.TryParse(statusUpdate.ReportScheduleId, out var scheduleId) || scheduleId == Guid.Empty ||
            string.IsNullOrWhiteSpace(statusUpdate.PatientId) ||
            string.IsNullOrWhiteSpace(statusUpdate.CorrelationId) ||
            statusUpdate.Timestamp == default ||
            !Enum.IsDefined(statusUpdate.Status))
        {
            throw new DeadLetterException("Invalid ReportStatusUpdated event identity, timestamp, or status.");
        }

        var reportEntry = await dbContext.ReportEntry
            .Where(entry => entry.ReportScheduleId == scheduleId && entry.PatientId == statusUpdate.PatientId)
            .Select(entry => new { entry.Id, entry.ReportSchedule.EnableSubmission })
            .SingleOrDefaultAsync(cancellationToken);

        if (reportEntry is null)
        {
            throw new TransientException("The ReportEntry for this status update does not exist yet.");
        }

        var reportEntryId = reportEntry.Id;
        var occurredAt = statusUpdate.Timestamp.UtcDateTime;
        var nextStatus = determineNextStatus(statusUpdate, reportEntry.EnableSubmission);
        var isTerminal = ReportEntryTerminalStatuses.PatientReporting.Contains(nextStatus);
        // Validation publishes success before ValidationComplete. A terminal failure to publish
        // ValidationComplete can therefore arrive after the entry has advanced to Submission.
        var latestAllowedStage = !statusUpdate.IsSuccess && statusUpdate.Status == PatientReportingStatus.Validation
            ? PatientReportingStatus.Submission
            : statusUpdate.Status;
        // Preserve handling for a failure reported without a recognized active stage.
        var allowedCurrentStages = AllowedCurrentStages.GetValueOrDefault(latestAllowedStage, ActiveStagesInOrder);
        await dbContext.ExecuteInTransactionAsync(async token =>
        {
            // Check the current stage in SQL so a concurrent update cannot cause a regression.
            var changedEntries = await dbContext.ReportEntry
                .Where(entry => entry.Id == reportEntryId &&
                    (!entry.PatientReportingStatus.HasValue ||
                        allowedCurrentStages.Contains(entry.PatientReportingStatus.Value)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(entry => entry.PatientReportingStatus, nextStatus)
                    .SetProperty(entry => entry.PatientReportingStatusUpdatedOn, occurredAt)
                    .SetProperty(entry => entry.ErrorMessage, statusUpdate.ErrorMessage), token);

            if (statusUpdate.ValidationResult is { } validationResult)
            {
                // Validation can arrive after submission, so it has its own event timestamp.
                await dbContext.ReportEntry
                    .Where(entry => entry.Id == reportEntryId &&
                        (entry.ValidationResultUpdatedOn == null || entry.ValidationResultUpdatedOn < occurredAt))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(entry => entry.ValidationPassed, validationResult.Passed)
                        .SetProperty(entry => entry.ValidationMessageCount, validationResult.MessageCount)
                        .SetProperty(entry => entry.ValidationResultUpdatedOn, occurredAt), token);
            }

            if (isTerminal && changedEntries > 0)
            {
                reportScheduledManager.RequestStatusRefresh(scheduleId);
                await dbContext.SaveChangesAsync(token);
            }
        }, cancellationToken);
    }

    private static PatientReportingStatus determineNextStatus(ReportStatusUpdatedValue statusUpdate, bool submissionEnabled)
    {
        if (!statusUpdate.IsSuccess) return PatientReportingStatus.Failed; //terminal
        if(statusUpdate.Status == PatientReportingStatus.PatientIdentified) return PatientReportingStatus.InitialAcquisition;
        if(statusUpdate.Status == PatientReportingStatus.InitialAcquisition) return PatientReportingStatus.InitialNormalization;
        if(statusUpdate.Status == PatientReportingStatus.InitialNormalization) return PatientReportingStatus.InitialEvaluation;
        if(statusUpdate.Status == PatientReportingStatus.InitialEvaluation)
        {
            if (statusUpdate.Reportable is true) return PatientReportingStatus.SupplementalAcquisition;
            if (statusUpdate.Reportable is false) return PatientReportingStatus.NotReportable; //terminal
            throw new DeadLetterException("ReportStatusUpdated event must include Reportable for InitialEvaluation success.");
        }
        if(statusUpdate.Status == PatientReportingStatus.SupplementalAcquisition) return PatientReportingStatus.SupplementalNormalization;
        if(statusUpdate.Status == PatientReportingStatus.SupplementalNormalization) return PatientReportingStatus.SupplementalEvaluation;
        if(statusUpdate.Status == PatientReportingStatus.SupplementalEvaluation) return PatientReportingStatus.Validation;
        if (statusUpdate.Status == PatientReportingStatus.Validation)
        {
            return submissionEnabled ? PatientReportingStatus.Submission : PatientReportingStatus.NotSubmitted; //terminal
        }
        if(statusUpdate.Status == PatientReportingStatus.Submission) return PatientReportingStatus.Submitted; //terminal
        throw new DeadLetterException($"ReportStatusUpdated event has invalid status {statusUpdate.Status} for transition.");
    }
}
