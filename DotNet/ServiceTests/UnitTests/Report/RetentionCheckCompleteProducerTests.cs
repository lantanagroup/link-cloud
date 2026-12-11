using System.Text;
using Azure;
using Confluent.Kafka;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers how Report's reply to a retention request goes onto RetentionCheckComplete, and what it says about
/// a failure.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionCheckCompleteProducerTests
{
    private const string CleanupId = "5b0d7a9e-2c1f-4e3a-9f6b-1d2c3b4a5e6f";
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 2, 0, 0, TimeSpan.Zero);

    private readonly Mock<IProducer<string, RetentionCheckCompleteValue>> _producer = new();
    private readonly RetentionCheckCompleteProducer _completions;

    public RetentionCheckCompleteProducerTests()
    {
        _completions = new RetentionCheckCompleteProducer(_producer.Object, new FakeTimeProvider(Now));
    }

    [Fact]
    public async Task SendAsync_Results_ProducesOneReplyKeyedByTheCleanupId()
    {
        Message<string, RetentionCheckCompleteValue>? sent = null;
        _producer
            .Setup(p => p.ProduceAsync("RetentionCheckComplete",
                                       It.IsAny<Message<string, RetentionCheckCompleteValue>>(),
                                       It.IsAny<CancellationToken>()))
            .Callback((string _, Message<string, RetentionCheckCompleteValue> m, CancellationToken _) => sent = m)
            .ReturnsAsync(new DeliveryResult<string, RetentionCheckCompleteValue>());
        List<RetentionReportResult> results = [_completions.Completed("a", 4), _completions.Failed("b", 2, "why")];

        await _completions.SendAsync(CleanupId, results, CancellationToken.None);

        Assert.NotNull(sent);
        Assert.Equal(CleanupId, sent.Key);
        Assert.Equal(CleanupId, Encoding.UTF8.GetString(sent.Headers.GetLastBytes("X-Correlation-Id")));
        Assert.Equal(CleanupId, sent.Value.RetentionCleanupId);
        Assert.Equal("Report", sent.Value.ServiceName);
        Assert.Equal(Now, sent.Value.CompletedDateTime);
        Assert.Null(sent.Value.Summary);
        Assert.Equal([("a", RetentionResultStatus.Completed, 4, null, Now),
                      ("b", RetentionResultStatus.Failed, 2, "why", Now)],
                     sent.Value.Reports!.Select(Fields));
    }

    [Fact]
    public async Task SendAsync_DeliveryFails_Throws()
    {
        _producer
            .Setup(p => p.ProduceAsync(It.IsAny<string>(),
                                       It.IsAny<Message<string, RetentionCheckCompleteValue>>(),
                                       It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ProduceException<string, RetentionCheckCompleteValue>(
                new Error(ErrorCode.Local_MsgTimedOut),
                new DeliveryResult<string, RetentionCheckCompleteValue>()));

        await Assert.ThrowsAsync<ProduceException<string, RetentionCheckCompleteValue>>(
            () => _completions.SendAsync(CleanupId, [], CancellationToken.None));
    }

    [Fact]
    public void ErrorMessage_StorageFailure_NamesTheTypeAndNeverQuotesTheMessage()
    {
        var storage = new RequestFailedException(403, "DELETE patient-123.ndjson was refused");
        var exhausted = new AggregateException("Retry failed for patient-123.ndjson", storage);

        Assert.Equal("Deleting failed: RequestFailedException",
                     RetentionCheckCompleteProducer.ErrorMessage(new ReportScrubException("Deleting failed", 1, storage)));
        Assert.Equal("Deleting failed: RequestFailedException",
                     RetentionCheckCompleteProducer.ErrorMessage(new ReportScrubException("Deleting failed", 1, exhausted)));
        Assert.Equal("Processing the retention request failed: RequestFailedException",
                     RetentionCheckCompleteProducer.ErrorMessage(storage));
    }

    [Fact]
    public void ErrorMessage_Refusal_IsTheReasonAlone()
    {
        var refusal = new ReportScrubException("The report is not pending deletion");

        Assert.Equal("The report is not pending deletion", RetentionCheckCompleteProducer.ErrorMessage(refusal));
    }

    private static (string?, RetentionResultStatus, long, string?, DateTimeOffset) Fields(RetentionReportResult result)
    {
        return (result.ReportScheduleId,
                result.Status,
                result.RecordsAffected,
                result.ErrorMessage,
                result.CompletedDateTime);
    }
}
