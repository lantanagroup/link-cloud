using System.Text;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.ResourceCache;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Utilities;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Workflow;

public sealed class WorkflowTests(WorkflowFixture fixture) : IClassFixture<WorkflowFixture>, IDisposable
{
    private readonly WorkflowHarness _harness = new(fixture);

    public void Dispose()
    {
        _harness.Dispose();
    }

    [Fact]
    public async Task Initial_Reportable_RequestsSupplementalData()
    {
        _harness.Cached = WorkflowHarness.ReadPatient(QueryType.Initial);

        await _harness.HandleAsync(_harness.CreateMessage(QueryType.Initial));

        var request = Assert.Single(_harness.DataRequests);
        Assert.Equal(_harness.FacilityId, request.Key);
        Assert.Equal("performance", KafkaHeaderHelper.GetMetricsMode(request.Headers));
        Assert.Equal("correlation", KafkaHeaderHelper.GetCorrelationId(request.Headers));
        AssertSameProperties("data-acquisition-requested.json", request.Value);
        Assert.Equal("Supplemental", request.Value.QueryType);
        Assert.Equal(WorkflowHarness.PatientId, request.Value.PatientId);
        Assert.Equal("report", Assert.Single(request.Value.ScheduledReports).ReportTrackingId);

        Assert.Empty(_harness.GeneratedReports);
        Assert.True((await _harness.ReadStatusAsync())!.Reports.Single().Reportable);
        var status = Assert.Single(_harness.StatusUpdates).Value;
        Assert.Equal((PatientReportingStatus.InitialEvaluation, true, true), (status.Status, status.IsSuccess, status.Reportable!.Value));
        _harness.VerifyCacheDeleted(Times.Never());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Initial_NotReportable_EndsThePatientsReport(bool hasResources)
    {
        _harness.Cached = hasResources ? WorkflowHarness.ReadPatient(QueryType.Initial) : [];
        var message = _harness.CreateMessage(QueryType.Initial);
        MoveOutOfPeriod(message.Message.Value.ScheduledReports![0]);

        await _harness.HandleAsync(message);

        var generated = Assert.Single(_harness.GeneratedReports);
        Assert.Null(generated.Key);
        Assert.False(generated.Value.Reportable);
        Assert.Null(generated.Value.MeasureReportUri);
        Assert.NotEmpty(generated.Value.MeasureReportId);
        Assert.Empty(_harness.DataRequests);
        Assert.False(Assert.Single(_harness.StatusUpdates).Value.Reportable);
        Assert.False((await _harness.ReadStatusAsync())!.Reports.Single().Reportable);
        _harness.VerifyCacheDeleted(Times.Once());
        _harness.VerifyDeadLettered(Times.Never());
    }

    [Fact]
    public async Task Supplemental_StoresTheFile_AndTellsReport()
    {
        await _harness.CompleteInitialAsync();

        await _harness.HandleAsync(_harness.CreateMessage(QueryType.Supplemental));

        var generated = Assert.Single(_harness.GeneratedReports).Value;
        AssertSameProperties("measure-report-generated-measureeval.json", generated);
        var file = $"{_harness.FacilityId}/report/patient-{WorkflowHarness.PatientId}-{ReferenceData.MeasureId}.mr";
        Assert.Equal((WorkflowHarness.PayloadRoot + file, file, true),
                     (generated.MeasureReportUri, generated.MeasureReportBlobName, generated.Reportable));

        var lines = await ReadLinesAsync(file);
        Assert.Equal($"MeasureReport/{generated.MeasureReportId}", lines[0]);
        Assert.Equal(ResourceNames(ReferenceData.ReadJavaPayload(WorkflowHarness.PatientId).Split('\n')), ResourceNames(lines));

        var status = Assert.Single(_harness.StatusUpdates).Value;
        Assert.Equal((PatientReportingStatus.SupplementalEvaluation, true, null), (status.Status, status.IsSuccess, status.Reportable));
        Assert.Empty(_harness.DataRequests);
        _harness.VerifyCacheDeleted(Times.Once());
    }

    [Fact]
    public async Task Supplemental_SkipsReportsThatAreNotReportable()
    {
        await _harness.CompleteInitialAsync(value => MoveOutOfPeriod(value.ScheduledReports![0]), "other", "report");

        await _harness.HandleAsync(_harness.CreateMessage(QueryType.Supplemental, "other", "report"));

        Assert.Equal("report", Assert.Single(_harness.GeneratedReports).Value.ReportTrackingId);
        Assert.Equal("report", Assert.Single(_harness.StatusUpdates).Value.ReportScheduleId);
    }

    [Fact]
    public async Task Supplemental_WithoutResources_FailsOnlyTheReportableReports()
    {
        await _harness.CompleteInitialAsync(value => MoveOutOfPeriod(value.ScheduledReports![0]), "other", "report");
        _harness.Cached = [];

        await _harness.HandleAsync(_harness.CreateMessage(QueryType.Supplemental, "other", "report"));

        _harness.Cache.Verify(cache => cache.GetWithSourceAsync("correlation", It.IsAny<CancellationToken>()), Times.Exactly(1 + 3));
        _harness.VerifyDeadLettered(Times.Once());
        Assert.Equal("ResourcesNormalized-Error", _harness.DeadLetters.Object.Topic);
        var status = Assert.Single(_harness.StatusUpdates).Value;
        Assert.Equal(("report", false), (status.ReportScheduleId, status.IsSuccess));
        Assert.StartsWith("Measure evaluation failed: InvalidOperationException: ", status.ErrorMessage);
        _harness.VerifyCacheDeleted(Times.Once());
    }

    [Fact]
    public async Task TemporaryFailure_IsTriedAgain()
    {
        _harness.Cache.SetupSequence(cache => cache.GetWithSourceAsync("correlation", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException())
                .ReturnsAsync(new ResourceCacheRead(WorkflowHarness.ReadPatient(QueryType.Initial), true));

        await _harness.HandleAsync(_harness.CreateMessage(QueryType.Initial));

        Assert.Single(_harness.DataRequests);
        Assert.True(Assert.Single(_harness.StatusUpdates).Value.IsSuccess);
        _harness.VerifyDeadLettered(Times.Never());
    }

    [Fact]
    public async Task UnknownMeasure_FailsWithoutAnotherTry()
    {
        _harness.Cached = WorkflowHarness.ReadPatient(QueryType.Initial);
        var message = _harness.CreateMessage(QueryType.Initial);
        message.Message.Value.ScheduledReports![0].ReportTypes = ["Other"];

        await _harness.HandleAsync(message);

        _harness.Cache.Verify(cache => cache.GetWithSourceAsync("correlation", It.IsAny<CancellationToken>()), Times.Once());
        Assert.False(Assert.Single(_harness.StatusUpdates).Value.IsSuccess);
        _harness.VerifyDeadLettered(Times.Once());
        Assert.Null(await _harness.ReadStatusAsync());
    }

    [Fact]
    public async Task MessageWithoutPatient_GoesToTheErrorTopic()
    {
        var message = _harness.CreateMessage(QueryType.Initial);
        message.Message.Value.PatientId = null;

        await _harness.HandleAsync(message);

        _harness.VerifyDeadLettered(Times.Once());
        Assert.Empty(_harness.StatusUpdates);
    }

    [Fact]
    public async Task ErrorTopicUnavailable_Throws_AndKeepsTheResources()
    {
        _harness.DeadLetters
                .Setup(handler => handler.HandleExceptionAsync(
                           It.IsAny<ConsumeResult<string, ResourcesNormalizedValue>>(),
                           It.IsAny<DeadLetterException>(),
                           It.IsAny<string>(),
                           It.IsAny<CancellationToken>()))
                .ThrowsAsync(new KafkaException(ErrorCode.Local_MsgTimedOut));
        var message = _harness.CreateMessage(QueryType.Initial);
        message.Message.Value.ReportableEvent = null;

        await Assert.ThrowsAsync<KafkaException>(() => _harness.HandleAsync(message));

        _harness.VerifyCacheDeleted(Times.Never());
    }

    [Fact]
    public async Task StatusThatCannotBeSent_DoesNotRepeatTheEvaluation()
    {
        _harness.Cached = WorkflowHarness.ReadPatient(QueryType.Initial);
        _harness.StatusUpdateFailure = new KafkaException(ErrorCode.Local_MsgTimedOut);

        await _harness.HandleAsync(_harness.CreateMessage(QueryType.Initial));

        Assert.Single(_harness.DataRequests);
        _harness.VerifyDeadLettered(Times.Never());
    }

    [Fact]
    public async Task Listener_AssignsItsPartition_AndCommitsAHandledMessage()
    {
        using var stop = new CancellationTokenSource();
        var message = _harness.CreateMessage(QueryType.Initial);
        message.Message.Value.PatientId = null;
        var consumer = new Mock<IConsumer<string, ResourcesNormalizedValue>>();
        consumer.SetupSequence(c => c.Consume(It.IsAny<CancellationToken>())).Returns(message).Throws(new OperationCanceledException());
        consumer.Setup(c => c.Commit(message)).Callback(stop.Cancel);
        ConsumerConfig? config = null;
        _harness.Consumers
                .Setup(factory => factory.CreateConsumer(
                           It.IsAny<ConsumerConfig>(),
                           It.IsAny<IDeserializer<string>>(),
                           It.IsAny<IDeserializer<ResourcesNormalizedValue>>()))
                .Callback((ConsumerConfig created, IDeserializer<string>? _, IDeserializer<ResourcesNormalizedValue>? _) => config = created)
                .Returns(consumer.Object);

        await _harness.Listener.StartAsync(stop.Token);
        await _harness.Listener.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(("measureeval-firely", false), (config!.GroupId, config.EnableAutoCommit));
        consumer.Verify(c => c.Assign(new TopicPartition("ResourcesNormalized", 1)), Times.Once());
        consumer.Verify(c => c.Subscribe(It.IsAny<string>()), Times.Never());
        consumer.Verify(c => c.Commit(message), Times.Once());
        _harness.VerifyDeadLettered(Times.Once());
    }

    private static void MoveOutOfPeriod(ScheduledReport report)
    {
        report.StartDate = report.StartDate.AddYears(-10);
        report.EndDate = report.EndDate.AddYears(-10);
    }

    // The fixtures are shared with the contract tests of the services on the other side of the topic.
    private static void AssertSameProperties<T>(string fixtureName, T value)
    {
        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Resources", fixtureName)))!.AsObject();
        var bytes = new JsonWithFhirMessageSerializer<T>().Serialize(value, new SerializationContext(MessageComponentType.Value, "topic"));
        var actual = JsonNode.Parse(Encoding.UTF8.GetString(bytes))!.AsObject();
        Assert.Equal(expected.Select(property => property.Key).Order(), actual.Select(property => property.Key).Order());
    }

    private async Task<string[]> ReadLinesAsync(string blobName)
    {
        var content = await fixture.Container.GetBlobClient(blobName).DownloadContentAsync();
        return content.Value.Content.ToString().Split('\n');
    }

    private static List<string> ResourceNames(string[] lines)
    {
        return lines.Where((_, index) => index % 2 == 0).Skip(1).Order(StringComparer.Ordinal).ToList();
    }
}
