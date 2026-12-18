using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

/// <summary>
/// The async methods of the retry and dead-letter handlers: they publish the same message as the synchronous
/// ones, and let a failed or canceled delivery reach the caller.
/// </summary>
[Trait("Category", "UnitTests")]
public class AcknowledgedErrorPublishTests
{
    private const string Topic = "Topic-Companion";
    private const string RetryTopic = "Topic-Companion-Retry-Service";

    private readonly Mock<IProducer<string, string>> _producer = new();
    private readonly List<Message<string, string>> _published = [];

    public AcknowledgedErrorPublishTests()
    {
        _producer
            .Setup(p => p.Produce(It.Is<string>(t => t == Topic || t == RetryTopic),
                                  It.IsAny<Message<string, string>>(),
                                  It.IsAny<Action<DeliveryReport<string, string>>>()))
            .Callback((string _, Message<string, string> message, Action<DeliveryReport<string, string>> _) =>
                _published.Add(message));
        _producer
            .Setup(p => p.ProduceAsync(It.Is<string>(t => t == Topic || t == RetryTopic), It.IsAny<Message<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback((string _, Message<string, string> message, CancellationToken _) => _published.Add(message))
            .ReturnsAsync(new DeliveryResult<string, string>());
    }

    public enum Publish
    {
        Retry,
        DeadLetter,
        Unreadable
    }

    [Theory]
    [InlineData(Publish.Retry)]
    [InlineData(Publish.DeadLetter)]
    [InlineData(Publish.Unreadable)]
    public async Task HandleAsync_Acknowledged_PublishesTheSameMessageAsTheSynchronousMethod(Publish publish)
    {
        Handle(publish);
        await HandleAsync(publish, CancellationToken.None);

        Assert.Equal(2, _published.Count);
        Assert.Equal("key", _published[1].Key);
        Assert.Equal("value", _published[1].Value);
        Assert.NotEmpty(_published[1].Headers);
        Assert.Equal(Headers(_published[0]), Headers(_published[1]));
    }

    [Theory]
    [InlineData(Publish.Retry)]
    [InlineData(Publish.DeadLetter)]
    [InlineData(Publish.Unreadable)]
    public async Task HandleAsync_DeliveryFails_Throws(Publish publish)
    {
        _producer
            .Setup(p => p.ProduceAsync(It.Is<string>(t => t == Topic || t == RetryTopic), It.IsAny<Message<string, string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ProduceException<string, string>(new Error(ErrorCode.Local_MsgTimedOut),
                                                              new DeliveryResult<string, string>()));

        await Assert.ThrowsAsync<ProduceException<string, string>>(() => HandleAsync(publish, CancellationToken.None));
    }

    [Theory]
    [InlineData(Publish.Retry)]
    [InlineData(Publish.DeadLetter)]
    [InlineData(Publish.Unreadable)]
    public async Task HandleAsync_CanceledWhileWaiting_Throws(Publish publish)
    {
        _producer
            .Setup(p => p.ProduceAsync(It.Is<string>(t => t == Topic || t == RetryTopic), It.IsAny<Message<string, string>>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, Message<string, string> _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new DeliveryResult<string, string>();
            });
        using var stop = new CancellationTokenSource();

        var handling = HandleAsync(publish, stop.Token);
        Assert.False(handling.IsCompleted);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handling.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private void Handle(Publish publish)
    {
        switch (publish)
        {
            case Publish.Retry:
                RetryHandler().HandleException(Record(), new TransientException("reason"), "facility");
                break;
            case Publish.DeadLetter:
                DeadLetterHandler().HandleException(Record(), new DeadLetterException("reason"), "facility");
                break;
            case Publish.Unreadable:
                DeadLetterHandler().HandleConsumeException(UnreadableRecord(), "facility");
                break;
        }
    }

    private Task HandleAsync(Publish publish, CancellationToken cancellationToken)
    {
        return publish switch
        {
            Publish.Retry => RetryHandler().HandleExceptionAsync(
                Record(), new TransientException("reason"), "facility", cancellationToken),
            Publish.DeadLetter => DeadLetterHandler().HandleExceptionAsync(
                Record(), new DeadLetterException("reason"), "facility", cancellationToken),
            _ => DeadLetterHandler().HandleConsumeExceptionAsync(UnreadableRecord(), "facility", cancellationToken)
        };
    }

    private TransientExceptionHandler<AcknowledgedErrorPublishTests, string, string> RetryHandler()
    {
        return new TransientExceptionHandler<AcknowledgedErrorPublishTests, string, string>(
            ProducerFactory(),
            new ServiceInformation { ServiceConfigName = "Service" },
            Mock.Of<IExceptionLogger<AcknowledgedErrorPublishTests>>())
        {
            Topic = Topic
        };
    }

    private DeadLetterExceptionHandler<AcknowledgedErrorPublishTests, string, string> DeadLetterHandler()
    {
        return new DeadLetterExceptionHandler<AcknowledgedErrorPublishTests, string, string>(
            ProducerFactory(),
            ProducerFactory(),
            new ServiceInformation { ServiceConfigName = "Service" },
            Mock.Of<IExceptionLogger<AcknowledgedErrorPublishTests>>())
        {
            Topic = Topic
        };
    }

    private IKafkaProducerFactory<string, string> ProducerFactory()
    {
        var factory = new Mock<IKafkaProducerFactory<string, string>>();
        factory
            .Setup(f => f.CreateProducer(It.IsAny<ProducerConfig>(), null, null, It.IsAny<bool>()))
            .Returns(_producer.Object);
        return factory.Object;
    }

    private static ConsumeResult<string, string> Record()
    {
        return new ConsumeResult<string, string>
        {
            TopicPartitionOffset = new TopicPartitionOffset("Topic", 2, 7),
            Message = new Message<string, string>
            {
                Key = "key",
                Value = "value",
                Headers = new Headers { { "X-Retry-Count", "1"u8.ToArray() } }
            }
        };
    }

    private static ConsumeException UnreadableRecord()
    {
        var record = new ConsumeResult<byte[], byte[]>
        {
            TopicPartitionOffset = new TopicPartitionOffset("Topic", 2, 7),
            Message = new Message<byte[], byte[]>
            {
                Key = "key"u8.ToArray(),
                Value = "value"u8.ToArray(),
                Headers = new Headers()
            }
        };

        return new ConsumeException(record, new Error(ErrorCode.Local_ValueDeserialization));
    }

    private static List<(string, string)> Headers(Message<string, string> message)
    {
        return message.Headers.Select(h => (h.Key, Encoding.UTF8.GetString(h.GetValueBytes()))).ToList();
    }
}
