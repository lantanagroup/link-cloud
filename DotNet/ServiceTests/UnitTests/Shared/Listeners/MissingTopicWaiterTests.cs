using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Listeners;
using Microsoft.Extensions.Logging;
using UnitTests.Shared.Auditing;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// Covers how a listener reports a missing topic: once at Error, then at Debug while it keeps waiting.
/// </summary>
[Trait("Category", "UnitTests")]
public class MissingTopicWaiterTests
{
    private readonly CapturingLogger<MissingTopicWaiterTests> _logger = new();

    [Theory]
    [InlineData(ErrorCode.UnknownTopicOrPart, true)]
    [InlineData(ErrorCode.Local_MsgTimedOut, false)]
    [InlineData(ErrorCode.Local_ValueDeserialization, false)]
    public void IsMissingTopic_ErrorCode_MatchesOnlyUnknownTopic(ErrorCode code, bool expected)
    {
        var exception = new ConsumeException(new ConsumeResult<byte[], byte[]>(), new Error(code));

        Assert.Equal(expected, MissingTopicWaiter.IsMissingTopic(exception));
    }

    [Fact]
    public async Task WaitAsync_CalledTwice_LogsErrorThenDebug()
    {
        var waiter = new MissingTopicWaiter(_logger, "SomeListener", "SomeTopic", TimeSpan.Zero);

        await waiter.WaitAsync(CancellationToken.None);
        await waiter.WaitAsync(CancellationToken.None);

        Assert.Collection(_logger.Entries,
                          first =>
                          {
                              Assert.Equal(LogLevel.Error, first.Level);
                              Assert.Contains("SomeTopic", first.Message);
                              Assert.Contains("SomeListener", first.Message);
                          },
                          second => Assert.Equal(LogLevel.Debug, second.Level));
    }

    [Fact]
    public async Task WaitAsync_HostStopping_ThrowsOperationCanceled()
    {
        var waiter = new MissingTopicWaiter(_logger, "SomeListener", "SomeTopic", TimeSpan.FromMinutes(5));
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(stopping.Token));
    }

    [Fact]
    public void Constructor_NegativeDelay_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new MissingTopicWaiter(_logger, "SomeListener", "SomeTopic", TimeSpan.FromSeconds(-1)));
    }
}
