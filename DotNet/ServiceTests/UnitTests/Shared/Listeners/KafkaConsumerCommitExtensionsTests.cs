using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Extensions;
using Microsoft.Extensions.Logging;
using Moq;
using UnitTests.Shared.Auditing;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// Covers which offset is committed after a consume error: past a record that can't be deserialized, and never
/// past one the client has not read yet.
/// </summary>
[Trait("Category", "UnitTests")]
public class KafkaConsumerCommitExtensionsTests
{
    private const string Topic = "PatientEvent";

    private readonly Mock<IConsumer<string, string>> _consumer = new();
    private readonly CapturingLogger<KafkaConsumerCommitExtensionsTests> _logger = new();
    private readonly List<TopicPartitionOffset> _committed = [];

    public KafkaConsumerCommitExtensionsTests()
    {
        _consumer
            .Setup(consumer => consumer.Commit(It.IsAny<IEnumerable<TopicPartitionOffset>>()))
            .Callback<IEnumerable<TopicPartitionOffset>>(offsets => _committed.AddRange(offsets));
    }

    [Theory]
    [InlineData(ErrorCode.Local_KeyDeserialization)]
    [InlineData(ErrorCode.Local_ValueDeserialization)]
    public void SafeCommitPastUnreadable_RecordCannotBeDeserialized_CommitsTheNextOffset(ErrorCode code)
    {
        _consumer.Object.SafeCommitPastUnreadable(ConsumeError(code, 41), _logger);

        var committed = Assert.Single(_committed);
        Assert.Equal(new TopicPartitionOffset(Topic, 2, 42), committed);
        Assert.Equal(7, committed.LeaderEpoch);
    }

    [Theory]
    [InlineData(ErrorCode.TopicAuthorizationFailed)]
    [InlineData(ErrorCode.MsgSizeTooLarge)]
    [InlineData(ErrorCode.Local_BadMsg)]
    public void SafeCommitPastUnreadable_BrokerOrFetchError_DoesNotMovePastTheReportedOffset(ErrorCode code)
    {
        _consumer.Object.SafeCommitPastUnreadable(ConsumeError(code, 41), _logger);

        Assert.Equal(new TopicPartitionOffset(Topic, 2, 41), Assert.Single(_committed));
    }

    [Fact]
    public void SafeCommitPastUnreadable_NoRecord_CommitsNothing()
    {
        var exception = new ConsumeException(null, new Error(ErrorCode.Local_ValueDeserialization));

        _consumer.Object.SafeCommitPastUnreadable(exception, _logger);

        _consumer.VerifyNoOtherCalls();
    }

    [Fact]
    public void SafeCommitPastUnreadable_CommitFails_LogsAWarningAndDoesNotThrow()
    {
        _consumer
            .Setup(consumer => consumer.Commit(It.IsAny<IEnumerable<TopicPartitionOffset>>()))
            .Throws(new KafkaException(new Error(ErrorCode.UnknownMemberId, "rebalanced")));

        _consumer.Object.SafeCommitPastUnreadable(ConsumeError(ErrorCode.Local_ValueDeserialization, 41), _logger);

        Assert.Equal(LogLevel.Warning, Assert.Single(_logger.Entries).Level);
    }

    private static ConsumeException ConsumeError(ErrorCode code, long offset)
    {
        var record = new ConsumeResult<byte[], byte[]>
        {
            TopicPartitionOffset = new TopicPartitionOffset(Topic, 2, offset, 7),
            Message = new Message<byte[], byte[]> { Headers = new Headers() }
        };

        return new ConsumeException(record, new Error(code));
    }
}
