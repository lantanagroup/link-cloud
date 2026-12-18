using System.Text;
using Azure;
using Confluent.Kafka;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Report.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UnitTests.Shared.Auditing;
using UnitTests.Shared.Listeners;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Runs the listener over scripted requests with the real retry and dead-letter handlers, and checks what it
/// sends to each topic, in what order, and what it commits.
/// </summary>
[Trait("Category", "UnitTests")]
public sealed class RetentionCheckRequestedListenerTests : IDisposable
{
    private const string CompleteTopic = "RetentionCheckComplete";
    private const string RetryTopic = "RetentionCheckRequested-Retry-Report";
    private const string ErrorTopic = "RetentionCheckRequested-Error";
    private const string StorageFailed = "Deleting the report's files from internal storage failed";

    private readonly string _cleanupId = Guid.NewGuid().ToString();
    private readonly Guid _reportA = Guid.NewGuid();
    private readonly Guid _reportB = Guid.NewGuid();
    private readonly Guid _reportC = Guid.NewGuid();

    private readonly ScriptedConsumer<string, RetentionCheckRequestedValue> _consumer = new();
    private readonly Mock<IReportRetentionScrubber> _scrubber = new();
    private readonly CapturingLogger<RetentionCheckRequestedListener> _logger = new();
    private readonly Queue<Exception> _replyFailures = new();
    private readonly HashSet<string> _failingTopics = [];

    // Everything the listener did to Kafka, in order.
    private readonly List<string> _actions = [];
    private readonly List<RetentionCheckCompleteValue> _replies = [];
    private readonly List<Message<string, RetentionCheckRequestedValue>> _republished = [];
    private ConsumerConfig? _consumerConfig;
    private Func<CancellationToken, Task> _whilePublishing = _ => Task.CompletedTask;

    public RetentionCheckRequestedListenerTests()
    {
        _consumer.Mock
            .Setup(c => c.Commit(It.IsAny<ConsumeResult<string, RetentionCheckRequestedValue>>()))
            .Callback((ConsumeResult<string, RetentionCheckRequestedValue> r) =>
                _actions.Add($"commit {r.Offset.Value}"));
        _consumer.Mock
            .Setup(c => c.Commit(It.IsAny<IEnumerable<TopicPartitionOffset>>()))
            .Callback((IEnumerable<TopicPartitionOffset> o) => _actions.Add($"commit next {o.Single().Offset.Value}"));
        _consumer.Mock
            .Setup(c => c.Seek(It.IsAny<TopicPartitionOffset>()))
            .Callback((TopicPartitionOffset o) => _actions.Add($"seek {o.Offset.Value}"));
    }

    public void Dispose()
    {
        _consumer.Dispose();
    }

    [Fact]
    public async Task Request_EveryReportDeleted_RepliesOnceAndThenCommits()
    {
        Deletes(_reportA, 4);
        Deletes(_reportB, 0);

        await RunAsync(Request(_reportA, _reportB));

        Assert.Equal([CompleteTopic, "commit 0"], _actions);
        var reply = Assert.Single(_replies);
        Assert.Equal(_cleanupId, reply.RetentionCleanupId);
        Assert.Equal("Report", reply.ServiceName);
        Assert.Equal([(_reportA, true, 4, null), (_reportB, true, 0, null)], Results(reply));
    }

    [Fact]
    public async Task Consumer_Always_CommitsByHandFromTheEarliestRequestAndAllowsALongOne()
    {
        await RunAsync();

        Assert.NotNull(_consumerConfig);
        Assert.Equal("Report", _consumerConfig.GroupId);
        Assert.False(_consumerConfig.EnableAutoCommit);
        Assert.Equal(AutoOffsetReset.Earliest, _consumerConfig.AutoOffsetReset);
        Assert.Equal(900_000, _consumerConfig.MaxPollIntervalMs);
    }

    [Fact]
    public void ShippedAppsettings_MaxBusyTime_IsLongerThanTheSlowestRequestKafkaAllows()
    {
        var settings = new ConfigurationBuilder()
            .AddJsonFile(ReportAppsettingsPath())
            .Build()
            .GetSection("KafkaListenerHealth")
            .Get<KafkaListenerHealthSettings>();

        Assert.NotNull(settings);
        Assert.True(settings.GetMaxBusyTime() > RetentionCheckRequestedListener.MaxPollInterval);
    }

    [Fact]
    public async Task Request_OneReportFails_CarriesOnAndReportsItWithoutARetry()
    {
        Deletes(_reportA, 4);
        Fails(_reportB, new ReportScrubException(StorageFailed, 2, new RequestFailedException(403, "refused")));
        Deletes(_reportC, 1);

        await RunAsync(Request(_reportA, _reportB, _reportC));

        Assert.Equal([CompleteTopic, "commit 0"], _actions);
        Assert.Equal([(_reportA, true, 4, null),
                      (_reportB, false, 2, $"{StorageFailed}: RequestFailedException"),
                      (_reportC, true, 1, null)],
                     Results(Assert.Single(_replies)));
    }

    [Fact]
    public async Task Request_SameCleanupIdAgain_IsProcessedAgain()
    {
        _scrubber
            .SetupSequence(s => s.ScrubAsync("facility", _reportA, RetentionMode.Scrub, It.IsAny<CancellationToken>()))
            .ReturnsAsync(4)
            .ReturnsAsync(0);
        Deletes(_reportB, 3);

        await RunAsync(Request(_reportA), Request(_reportA, _reportB));

        Assert.Equal(2, _replies.Count);
        Assert.Equal([(_reportA, true, 4, null)], Results(_replies[0]));
        Assert.Equal([(_reportA, true, 0, null), (_reportB, true, 3, null)], Results(_replies[1]));
    }

    [Theory]
    [InlineData("Report")]
    [InlineData("Validation,REPORT")]
    [InlineData("")]
    public async Task Request_AddressedToReport_IsAnswered(string participants)
    {
        Deletes(_reportA, 1);
        var request = Request(_reportA);
        request.Message.Value.Participants =
            participants.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

        await RunAsync(request);

        Assert.Single(_replies);
    }

    [Fact]
    public async Task Request_AddressedToOthers_IsCommittedWithoutAReply()
    {
        var request = Request(_reportA);
        request.Message.Value.Participants = ["Validation", "MeasureEval"];

        await RunAsync(request);

        Assert.Equal(["commit 0"], _actions);
        _scrubber.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("no value")]
    [InlineData("cleanup id is not a UUID")]
    [InlineData("undefined mode")]
    [InlineData("no reports")]
    [InlineData("null reports")]
    public async Task Request_Malformed_GoesToTheErrorTopicWithoutAReply(string problem)
    {
        var request = Request(_reportA);
        switch (problem)
        {
            case "no value": request.Message.Value = null!; break;
            case "cleanup id is not a UUID": request.Message.Value.RetentionCleanupId = "not-a-uuid"; break;
            case "undefined mode": request.Message.Value.Mode = (RetentionMode)7; break;
            case "no reports": request.Message.Value.Reports = []; break;
            case "null reports": request.Message.Value.Reports = null!; break;
        }

        await RunAsync(request);

        Assert.Equal([ErrorTopic, "commit 0"], _actions);
        _scrubber.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Request_UnusableOrRepeatedReportIds_AnswersEachReportOnce()
    {
        Deletes(_reportA, 1);
        var request = Request(_reportA, _reportA);
        request.Message.Value.Reports.Add(Entry("not-a-uuid"));
        request.Message.Value.Reports.Add(Entry(null!));
        request.Message.Value.Reports.Add(null!);

        await RunAsync(request);

        Assert.Equal([(_reportA, true, 1, null)], Results(Assert.Single(_replies)));
        Assert.Equal(3, _logger.Entries.Count(e => e.Level == LogLevel.Warning));
    }

    [Theory]
    [InlineData(null, "1")]
    [InlineData("1", "2")]
    [InlineData("2", "3")]
    public async Task Request_StorageDownWithRetriesLeft_GoesToRetryForReportAloneWithoutAReply(string? retryCount,
                                                                                               string nextCount)
    {
        Deletes(_reportA, 4);
        Fails(_reportB, Outage(2));
        var request = Request(_reportA, _reportB, _reportC);
        AddHeader(request, "X-Retry-Count", retryCount);
        // Left by another service, for example on a request replayed by hand.
        AddHeader(request, "X-Exception-Service", "Validation");

        await RunAsync(request);

        Assert.Equal([RetryTopic, "commit 0"], _actions);
        var retried = Assert.Single(_republished);
        Assert.Equal(_cleanupId, retried.Key);
        Assert.Equal(["Report"], retried.Value.Participants);
        Assert.Equal(3, retried.Value.Reports.Count);
        Assert.Equal([nextCount], HeaderValues(retried, "X-Retry-Count"));
        Assert.Equal(["Report"], HeaderValues(retried, "X-Exception-Service"));
        AssertNoPatientId(retried);
        // The outage would hit every report, so the rest are not tried.
        _scrubber.Verify(s => s.ScrubAsync(It.IsAny<string>(),
                                           _reportC,
                                           It.IsAny<RetentionMode>(),
                                           It.IsAny<CancellationToken>()),
                         Times.Never);
    }

    [Fact]
    public async Task Request_StorageDownOnTheLastAttempt_RepliesAllFailedBeforeTheErrorTopic()
    {
        Deletes(_reportA, 4);
        Fails(_reportB, Outage(2));
        var request = Request(_reportA, _reportB, _reportC);
        AddHeader(request, "X-Retry-Count", "3");

        await RunAsync(request);

        Assert.Equal([CompleteTopic, ErrorTopic, "commit 0"], _actions);
        const string message = $"{StorageFailed}: RequestFailedException";
        // What this attempt deleted is counted, although every report is reported as failed.
        Assert.Equal([(_reportA, false, 4, message), (_reportB, false, 2, message), (_reportC, false, 0, message)],
                     Results(Assert.Single(_replies)));
        var deadLetter = Assert.Single(_republished);
        Assert.Equal(["Report"], deadLetter.Value.Participants);
        AssertNoPatientId(deadLetter);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Request_ReplyCannotBeSent_IsReadAgainAndNotCommitted(bool lastAttempt)
    {
        var request = Request(_reportA);
        if (lastAttempt)
        {
            Fails(_reportA, Outage(0));
            AddHeader(request, "X-Retry-Count", "3");
        }
        else
        {
            Deletes(_reportA, 4);
        }

        _replyFailures.Enqueue(new ProduceException<string, RetentionCheckCompleteValue>(
            new Error(ErrorCode.Local_MsgTimedOut),
            new DeliveryResult<string, RetentionCheckCompleteValue>()));

        await RunAsync(request);

        Assert.Equal(["seek 0"], _actions);
    }

    [Fact]
    public async Task Request_RetryIsNotDelivered_IsReadAgainAndNotCommitted()
    {
        Fails(_reportA, Outage(0));
        _failingTopics.Add(RetryTopic);

        await RunAsync(Request(_reportA));

        Assert.Equal(["seek 0"], _actions);
        Assert.Empty(_replies);
    }

    [Fact]
    public async Task Request_OutOfRetriesAndTheErrorTopicFails_IsAnsweredButReadAgainAndNotCommitted()
    {
        Fails(_reportA, Outage(0));
        _failingTopics.Add(ErrorTopic);
        var request = Request(_reportA);
        AddHeader(request, "X-Retry-Count", "3");

        await RunAsync(request);

        Assert.Equal([CompleteTopic, "seek 0"], _actions);
    }

    [Fact]
    public async Task Request_MalformedAndTheErrorTopicFails_IsReadAgainAndNotCommitted()
    {
        _failingTopics.Add(ErrorTopic);

        await RunAsync(Request());

        Assert.Equal(["seek 0"], _actions);
    }

    [Fact]
    public async Task Record_CannotBeDeserializedAndTheErrorTopicFails_IsReadAgainAndNotCommitted()
    {
        _failingTopics.Add(ErrorTopic);
        _consumer.ThenThrow(ScriptedConsumer<string, RetentionCheckRequestedValue>.UndeserializableRecord(
            "RetentionCheckRequested", 4));

        await RunAsync();

        Assert.Equal(["seek 4"], _actions);
    }

    [Fact]
    public async Task Request_ServiceStopsDuringTheRetryPublish_IsNotCommitted()
    {
        using var stop = new CancellationTokenSource();
        Fails(_reportA, Outage(0));
        _consumer.ThenReturn(Request(_reportA));
        _whilePublishing = async token =>
        {
            await stop.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        using var listener = CreateListener();

        await listener.StartAsync(stop.Token);
        await listener.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(_actions);
    }

    [Fact]
    public async Task Request_ServiceStopsPartWay_IsNeitherAnsweredNorCommitted()
    {
        using var stop = new CancellationTokenSource();
        _scrubber
            .Setup(s => s.ScrubAsync("facility", _reportA, RetentionMode.Scrub, It.IsAny<CancellationToken>()))
            .Returns(async (string _, Guid _, RetentionMode _, CancellationToken token) =>
            {
                await stop.CancelAsync();
                token.ThrowIfCancellationRequested();
                return 1;
            });
        _consumer.ThenReturn(Request(_reportA, _reportB));
        using var listener = CreateListener();

        await listener.StartAsync(stop.Token);
        await listener.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));

        _scrubber.Verify(s => s.ScrubAsync("facility", _reportA, RetentionMode.Scrub, It.IsAny<CancellationToken>()),
                         Times.Once);
        Assert.Empty(_actions);
    }

    [Fact]
    public async Task Request_FailureQuotesAPatientId_RepliesWithItsTypeAndLogsTheCleanupId()
    {
        Fails(_reportA, new ReportScrubException(
            StorageFailed, 0, new RequestFailedException(403, "DELETE patient-123.ndjson was refused")));

        await RunAsync(Request(_reportA));

        Assert.Equal([(_reportA, false, 0, $"{StorageFailed}: RequestFailedException")],
                     Results(Assert.Single(_replies)));
        var error = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains(_cleanupId, error.Message);
    }

    [Fact]
    public async Task Record_CannotBeDeserialized_GoesToTheErrorTopicAndIsCommittedPast()
    {
        _consumer.ThenThrow(ScriptedConsumer<string, RetentionCheckRequestedValue>.UndeserializableRecord(
            "RetentionCheckRequested", 4));

        await RunAsync();

        Assert.Equal([ErrorTopic, "commit next 5"], _actions);
    }

    private static string ReportAppsettingsPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "DotNet", "Report", "appsettings.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Report's appsettings.json was not found from the test output directory.");
    }

    private async Task RunAsync(params ConsumeResult<string, RetentionCheckRequestedValue>[] requests)
    {
        foreach (var request in requests)
        {
            _consumer.ThenReturn(request);
        }

        using var listener = CreateListener();
        await _consumer.RunAsync(listener);
    }

    private RetentionCheckRequestedListener CreateListener()
    {
        var consumerFactory = new Mock<IKafkaConsumerFactory<string, RetentionCheckRequestedValue>>();
        consumerFactory
            .Setup(f => f.CreateConsumer(It.IsAny<ConsumerConfig>(), null, null))
            .Callback((ConsumerConfig config,
                       IDeserializer<string>? _,
                       IDeserializer<RetentionCheckRequestedValue>? _,
                       KafkaAssignmentTracker? _) => _consumerConfig = config)
            .Returns(_consumer.Mock.Object);

        var services = new ServiceCollection().AddSingleton(_scrubber.Object).BuildServiceProvider();
        var serviceInformation = new ServiceInformation { ServiceConfigName = "Report" };
        var exceptionLogger = Mock.Of<IExceptionLogger<RetentionCheckRequestedListener>>();
        var requests = ProducerFactory<RetentionCheckRequestedValue>(_republished.Add);
        var unreadable = ProducerFactory<string>(_ => { });

        return new RetentionCheckRequestedListener(
            _logger,
            consumerFactory.Object,
            serviceInformation,
            Options.Create(new ConsumerSettings { ConsumerRetryDuration = ["PT1S", "PT1S", "PT1S"] }),
            new DeadLetterExceptionHandler<RetentionCheckRequestedListener, string, string>(
                unreadable, unreadable, serviceInformation, exceptionLogger),
            new DeadLetterExceptionHandler<RetentionCheckRequestedListener, string, RetentionCheckRequestedValue>(
                requests, unreadable, serviceInformation, exceptionLogger),
            new TransientExceptionHandler<RetentionCheckRequestedListener, string, RetentionCheckRequestedValue>(
                requests, serviceInformation, exceptionLogger),
            new RetentionCheckCompleteProducer(CompletionProducer(), TimeProvider.System),
            services.GetRequiredService<IServiceScopeFactory>())
        {
            RedeliveryDelay = TimeSpan.Zero
        };
    }

    private IProducer<string, RetentionCheckCompleteValue> CompletionProducer()
    {
        var producer = new Mock<IProducer<string, RetentionCheckCompleteValue>>();
        producer
            .Setup(p => p.ProduceAsync(It.IsAny<string>(),
                                       It.IsAny<Message<string, RetentionCheckCompleteValue>>(),
                                       It.IsAny<CancellationToken>()))
            .Returns((string topic, Message<string, RetentionCheckCompleteValue> message, CancellationToken _) =>
            {
                if (_replyFailures.TryDequeue(out var failure))
                {
                    return Task.FromException<DeliveryResult<string, RetentionCheckCompleteValue>>(failure);
                }

                _actions.Add(topic);
                _replies.Add(message.Value);
                return Task.FromResult(new DeliveryResult<string, RetentionCheckCompleteValue>());
            });
        return producer.Object;
    }

    private IKafkaProducerFactory<string, TValue> ProducerFactory<TValue>(Action<Message<string, TValue>> record)
    {
        var producer = new Mock<IProducer<string, TValue>>();
        producer
            .Setup(p => p.ProduceAsync(It.IsAny<string>(),
                                       It.IsAny<Message<string, TValue>>(),
                                       It.IsAny<CancellationToken>()))
            .Returns(async (string topic, Message<string, TValue> message, CancellationToken token) =>
            {
                await _whilePublishing(token);

                if (_failingTopics.Contains(topic))
                {
                    throw new ProduceException<string, TValue>(new Error(ErrorCode.Local_MsgTimedOut),
                                                               new DeliveryResult<string, TValue>());
                }

                _actions.Add(topic);
                record(message);
                return new DeliveryResult<string, TValue>();
            });

        var factory = new Mock<IKafkaProducerFactory<string, TValue>>();
        factory
            .Setup(f => f.CreateProducer(It.IsAny<ProducerConfig>(), null, null, It.IsAny<bool>()))
            .Returns(producer.Object);
        return factory.Object;
    }

    private void Deletes(Guid reportScheduleId, long count)
    {
        _scrubber
            .Setup(s => s.ScrubAsync("facility", reportScheduleId, RetentionMode.Scrub, It.IsAny<CancellationToken>()))
            .ReturnsAsync(count);
    }

    private void Fails(Guid reportScheduleId, Exception failure)
    {
        _scrubber
            .Setup(s => s.ScrubAsync("facility", reportScheduleId, RetentionMode.Scrub, It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);
    }

    // What the storage client throws once its own retries run out.
    private static ReportScrubException Outage(long deleted)
    {
        return new ReportScrubException(
            StorageFailed,
            deleted,
            new AggregateException(new RequestFailedException(0, "DELETE patient-123.ndjson: connection refused")));
    }

    private ConsumeResult<string, RetentionCheckRequestedValue> Request(params Guid[] reportScheduleIds)
    {
        var now = new DateTimeOffset(2026, 12, 10, 2, 0, 0, TimeSpan.Zero);

        return new ConsumeResult<string, RetentionCheckRequestedValue>
        {
            TopicPartitionOffset = new TopicPartitionOffset("RetentionCheckRequested", 0, 0),
            Message = new Message<string, RetentionCheckRequestedValue>
            {
                Key = _cleanupId,
                Value = new RetentionCheckRequestedValue
                {
                    RetentionCleanupId = _cleanupId,
                    InitiatedBy = RetentionInitiatedBy.Scheduled,
                    InitiatedDateTime = now,
                    Mode = RetentionMode.Scrub,
                    CutoffDateTime = now.AddMonths(-3),
                    Reports = reportScheduleIds.Select(id => Entry(id.ToString())).ToList()
                },
                Headers = new Headers()
            }
        };
    }

    private static RetentionReport Entry(string reportScheduleId)
    {
        return new RetentionReport
        {
            FacilityId = "facility",
            ReportScheduleId = reportScheduleId,
            CutoffDateTime = new DateTimeOffset(2026, 9, 10, 2, 0, 0, TimeSpan.Zero)
        };
    }

    private static void AddHeader(ConsumeResult<string, RetentionCheckRequestedValue> request,
                                  string key,
                                  string? value)
    {
        if (value is not null)
        {
            request.Message.Headers.Add(key, Encoding.UTF8.GetBytes(value));
        }
    }

    private static List<string> HeaderValues(Message<string, RetentionCheckRequestedValue> message, string key)
    {
        return message.Headers
            .Where(h => h.Key == key)
            .Select(h => Encoding.UTF8.GetString(h.GetValueBytes()))
            .ToList();
    }

    private static void AssertNoPatientId(Message<string, RetentionCheckRequestedValue> message)
    {
        Assert.All(message.Headers,
                   h => Assert.DoesNotContain("patient-", Encoding.UTF8.GetString(h.GetValueBytes())));
    }

    private static List<(Guid, bool, long, string?)> Results(RetentionCheckCompleteValue reply)
    {
        return reply.Reports!
            .Select(r => (Guid.Parse(r.ReportScheduleId!),
                          r.Status == RetentionResultStatus.Completed,
                          r.RecordsAffected,
                          r.ErrorMessage))
            .ToList();
    }
}
