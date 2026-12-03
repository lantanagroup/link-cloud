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
    Task UpdateReportStatusAsync(ReportStatusUpdatedValue statusUpdate, CancellationToken cancellationToken);
}

public class ReportStatusManager(ReportDbContext dbContext) : IReportStatusManager
{
    private static readonly JsonSerializerOptions AdditionalInfoJsonOptions = new(JsonSerializerOptions.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task UpdateReportStatusAsync(ReportStatusUpdatedValue statusUpdate, CancellationToken cancellationToken)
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

        var entryId = await dbContext.ReportEntry
            .Where(entry => entry.ReportScheduleId == scheduleId && entry.PatientId == statusUpdate.PatientId)
            .Select(entry => (Guid?)entry.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (entryId is not { } reportEntryId)
        {
            throw new TransientException("The ReportEntry for this status update does not exist yet.");
        }

        var occurredAt = statusUpdate.Timestamp.UtcDateTime;
        var nextStatus = determineNextStatus(statusUpdate);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Compare in the UPDATE so a concurrent delivery cannot overwrite a newer status.
        await dbContext.ReportEntry
            .Where(entry => entry.Id == reportEntryId &&
                (entry.PatientReportingStatusUpdatedOn == null || entry.PatientReportingStatusUpdatedOn < occurredAt))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entry => entry.PatientReportingStatus, nextStatus)
                .SetProperty(entry => entry.PatientReportingStatusUpdatedOn, occurredAt), cancellationToken);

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

    private static PatientReportingStatus determineNextStatus(ReportStatusUpdatedValue statusUpdate)
    {
        if (!statusUpdate.IsSuccess) return PatientReportingStatus.Failed;
        if(statusUpdate.Status == PatientReportingStatus.PatientIdentified) return PatientReportingStatus.InitialAcquisition;
        if(statusUpdate.Status == PatientReportingStatus.InitialAcquisition) return PatientReportingStatus.InitialNormalization;
        if(statusUpdate.Status == PatientReportingStatus.InitialNormalization) return PatientReportingStatus.InitialEvaluation;
        if(statusUpdate.Status == PatientReportingStatus.InitialEvaluation)
        {
            if (statusUpdate.Reportable is true) return PatientReportingStatus.SupplementalAcquisition;
            if (statusUpdate.Reportable is false) return PatientReportingStatus.NotReportable;
            throw new DeadLetterException("ReportStatusUpdated event must include Reportable for InitialEvaluation success.");
        }
        if(statusUpdate.Status == PatientReportingStatus.SupplementalAcquisition) return PatientReportingStatus.SupplementalNormalization;
        if(statusUpdate.Status == PatientReportingStatus.SupplementalNormalization) return PatientReportingStatus.SupplementalEvaluation;
        if(statusUpdate.Status == PatientReportingStatus.SupplementalEvaluation) return PatientReportingStatus.Validation;
        if(statusUpdate.Status == PatientReportingStatus.Validation) return PatientReportingStatus.Submission;
        //TODO: after validation we must determine if the report should be submitted and if so, it is marked for Submission. If not, we must mark it as NotSubmitted.
        if(statusUpdate.Status == PatientReportingStatus.Submission) return PatientReportingStatus.Submitted; //this only happens if the report is submitted successfully. If not, it will be marked as NotSubmitted.
        throw new DeadLetterException($"ReportStatusUpdated event has invalid status {statusUpdate.Status} for transition.");
    }
}
