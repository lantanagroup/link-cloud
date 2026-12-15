using LantanaGroup.Link.Shared.Application.Listeners;
using Microsoft.Extensions.Hosting;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// A hosted service that only reports a listener status, which a test sets directly.
/// </summary>
internal sealed class FakeKafkaListener : IHostedService, IKafkaListenerStatusSource
{
    /// <summary>
    /// Creates a listener in the given state since the given time.
    /// </summary>
    public FakeKafkaListener(string name, KafkaListenerState state, DateTimeOffset since)
    {
        Status = new KafkaListenerStatus(name, name + "Topic", since);
        Status.Set(state, since);
    }

    /// <summary>
    /// The status the health check reads.
    /// </summary>
    public KafkaListenerStatus Status { get; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
