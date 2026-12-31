using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;

namespace LantanaGroup.Link.MeasureEvalFirely.Services;

/// <summary>
/// Produces the events that move a patient on: to the supplemental acquisition, or to Report.
/// </summary>
public class EvaluationEventProducer(
    IProducer<string, DataAcquisitionRequestedValue> dataAcquisitionRequested,
    IProducer<string, MeasureReportGeneratedValue> measureReportGenerated)
{
    public Task RequestSupplementalDataAsync(EvaluationRequest request, Headers sourceHeaders, CancellationToken cancellationToken)
    {
        var message = new Message<string, DataAcquisitionRequestedValue>
        {
            Key = request.FacilityId,
            Headers = CreateHeaders(request.CorrelationId, sourceHeaders),
            Value = new DataAcquisitionRequestedValue
            {
                PatientId = request.PatientId,
                QueryType = nameof(QueryType.Supplemental),
                ReportableEvent = request.ReportableEvent,
                ScheduledReports = [.. request.ScheduledReports]
            }
        };
        return dataAcquisitionRequested.ProduceAsync(nameof(KafkaTopic.DataAcquisitionRequested), message, cancellationToken);
    }

    /// <param name="status">The patient.</param>
    /// <param name="report">The evaluated report. Whether it is reportable has to be set.</param>
    /// <param name="measureReportId">The id of the MeasureReport.</param>
    /// <param name="payload">Where the patient's data was stored, or null for a patient who is not reportable.</param>
    /// <param name="sourceHeaders">The headers of the message being handled.</param>
    /// <param name="cancellationToken">Cancels the produce.</param>
    public Task ReportGeneratedAsync(
        PatientEvaluationStatus status,
        PatientEvaluationReport report,
        string measureReportId,
        StoredPayload? payload,
        Headers sourceHeaders,
        CancellationToken cancellationToken)
    {
        var message = new Message<string, MeasureReportGeneratedValue>
        {
            Headers = CreateHeaders(status.CorrelationId, sourceHeaders),
            Value = new MeasureReportGeneratedValue
            {
                MeasureReportId = measureReportId,
                FacilityId = status.FacilityId,
                ReportTrackingId = report.ReportTrackingId,
                PatientId = status.PatientId,
                ReportType = report.ReportType,
                MeasureReportUri = payload?.Uri,
                MeasureReportBlobName = payload?.BlobName,
                Reportable = report.Reportable == true
            }
        };
        return measureReportGenerated.ProduceAsync(nameof(KafkaTopic.MeasureReportGenerated), message, cancellationToken);
    }

    internal static Headers CreateHeaders(string correlationId, Headers? sourceHeaders)
    {
        var headers = new Headers
        {
            { KafkaConstants.HeaderConstants.CorrelationId, Encoding.UTF8.GetBytes(correlationId) }
        };
        KafkaHeaderHelper.CopyMetricsMode(sourceHeaders, headers);
        return headers;
    }
}
