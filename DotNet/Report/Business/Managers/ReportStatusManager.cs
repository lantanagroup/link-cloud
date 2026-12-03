using System.Text.Json;
using System.Text.Json.Serialization;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Report.Domain.Managers;

public interface IReportStatusManager
{
    Task UpdateReportEntryStatusAsync(ReportStatusUpdatedValue statusUpdate, CancellationToken cancellationToken);
}

public class ReportStatusManager(ReportDbContext dbContext) : IReportStatusManager
{
    private static readonly JsonSerializerOptions AdditionalInfoJsonOptions = new(JsonSerializerOptions.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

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
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Enforce both checks in SQL so the first terminal status wins even during concurrent delivery.
        // There is a slim chance that intermediate statuses could be out of order if clocks are wrong, but the terminal status will always be correct.
        var changedEntries = await dbContext.ReportEntry
            .Where(entry => entry.Id == reportEntryId &&
                (!entry.PatientReportingStatus.HasValue ||
                    !ReportEntryTerminalStatuses.PatientReporting.Contains(entry.PatientReportingStatus.Value)) &&
                (isTerminal || entry.PatientReportingStatusUpdatedOn == null || entry.PatientReportingStatusUpdatedOn < occurredAt))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entry => entry.PatientReportingStatus, nextStatus)
                .SetProperty(entry => entry.PatientReportingStatusUpdatedOn, occurredAt), cancellationToken);

        if (isTerminal && changedEntries > 0)
        {
            dbContext.ReportScheduleStatusRefreshRequest.Add(new ReportScheduleStatusRefreshRequest { ReportScheduleId = scheduleId });
        }

        if (statusUpdate.ValidationResult is { } validationResult)
        {
            // Validation can arrive after submission, so it has its own event timestamp.
            await dbContext.ReportEntry
                .Where(entry => entry.Id == reportEntryId &&
                    (entry.ValidationResultUpdatedOn == null || entry.ValidationResultUpdatedOn < occurredAt))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(entry => entry.ValidationPassed, validationResult.Passed)
                    .SetProperty(entry => entry.ValidationMessageCount, validationResult.MessageCount)
                    .SetProperty(entry => entry.ValidationResultUpdatedOn, occurredAt), cancellationToken);
        }

        dbContext.ReportEntryPatientStatusHistory.Add(new ReportEntryPatientStatusHistory
        {
            ReportEntryId = reportEntryId,
            OccurredAt = occurredAt,
            Status = statusUpdate.Status,
            IsSuccess = statusUpdate.IsSuccess,
            ErrorMessage = statusUpdate.ErrorMessage,
            ProcessingTime = statusUpdate.ProcessingTime
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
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
