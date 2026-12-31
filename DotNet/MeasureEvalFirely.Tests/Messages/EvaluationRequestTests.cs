using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.SerDes;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Messages;

public class EvaluationRequestTests
{
    /// <summary>The file that Normalization's and MeasureEval's contract tests use too.</summary>
    [Fact]
    public void Create_AcceptsTheContractMessage()
    {
        var message = Deserialize(ReferenceData.ReadContract("resources-normalized.json"));

        var request = EvaluationRequest.Create("Hospital1", message);

        Assert.Equal(("Hospital1", "patient-001", "corr-001", QueryType.Supplemental, "Discharge"),
                     (request.FacilityId, request.PatientId, request.CorrelationId, request.Phase, request.ReportableEvent));
        var report = Assert.Single(request.ScheduledReports);
        Assert.Equal(["NHSNdQMAcuteCareHospitalInitialPopulation"], report.ReportTypes);
        Assert.Equal(new DateTime(2026, 10, 1, 5, 0, 0, DateTimeKind.Utc), report.StartDate.ToUniversalTime());
        Assert.Equal(Frequency.Monthly, report.Frequency);
    }

    [Fact]
    public void Create_Throws_WhenSomethingIsMissing()
    {
        AssertRejected(message => message.PatientId = null);
        AssertRejected(message => message.CacheKey = "");
        AssertRejected(message => message.QueryType = "Other");
        AssertRejected(message => message.QueryType = "7");
        AssertRejected(message => message.ReportableEvent = null);
        AssertRejected(message => message.ScheduledReports = []);
        AssertRejected(message => message.ScheduledReports![0].ReportTrackingId = null);
        AssertRejected(_ => { }, facilityId: "");
        Assert.Throws<DeadLetterException>(() => EvaluationRequest.Create("facility", null));
    }

    private static void AssertRejected(Action<ResourcesNormalizedValue> change, string facilityId = "facility")
    {
        var message = TestMessages.Create(QueryType.Initial);
        change(message);
        Assert.Throws<DeadLetterException>(() => EvaluationRequest.Create(facilityId, message));
    }

    private static ResourcesNormalizedValue Deserialize(string json)
    {
        return new JsonWithFhirMessageDeserializer<ResourcesNormalizedValue>().Deserialize(
            Encoding.UTF8.GetBytes(json), false, new SerializationContext(MessageComponentType.Value, "topic"));
    }
}
