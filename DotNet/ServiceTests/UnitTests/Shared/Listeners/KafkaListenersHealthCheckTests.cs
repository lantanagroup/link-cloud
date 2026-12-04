using LantanaGroup.Link.Shared.Application.Health;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// Covers the listener health check: a waiting listener is healthy however long it waits, a busy one only until
/// the limit, and a failed one never.
/// </summary>
[Trait("Category", "UnitTests")]
public class KafkaListenersHealthCheckTests
{
    private static readonly TimeSpan MaxBusyTime = TimeSpan.FromMinutes(10);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task CheckHealthAsync_ListenerWaitingForHours_ReturnsHealthy()
    {
        var result = await CheckAsync(Listener("Idle", KafkaListenerState.Waiting, TimeSpan.FromHours(6)));

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_ListenerBusyUnderTheLimit_ReturnsHealthy()
    {
        var result = await CheckAsync(Listener("Slow", KafkaListenerState.Busy, MaxBusyTime));

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_ListenerBusyPastTheLimit_ReturnsUnhealthyNamingIt()
    {
        var result = await CheckAsync(Listener("Healthy", KafkaListenerState.Waiting, TimeSpan.FromHours(1)),
                                      Listener("Stuck", KafkaListenerState.Busy, TimeSpan.FromMinutes(12)));

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("Stuck on topic StuckTopic", result.Description);
        Assert.Contains("00:12:00", result.Description);
        Assert.DoesNotContain("Healthy on topic", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_ListenerFailed_ReturnsUnhealthyNamingIt()
    {
        var result = await CheckAsync(Listener("Broken", KafkaListenerState.Failed, TimeSpan.Zero));

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("Broken on topic BrokenTopic has stopped consuming", result.Description);
    }

    [Theory]
    [InlineData(KafkaListenerState.Starting)]
    [InlineData(KafkaListenerState.WaitingForTopic)]
    [InlineData(KafkaListenerState.Stopped)]
    public async Task CheckHealthAsync_ListenerNotBusyAndNotFailed_ReturnsHealthyHoweverLong(KafkaListenerState state)
    {
        var result = await CheckAsync(Listener("Listener", state, TimeSpan.FromDays(2)));

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_NoListeners_ReturnsHealthy()
    {
        var result = await CheckAsync(new Mock<IHostedService>().Object);

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Empty(result.Data);
    }

    [Fact]
    public async Task CheckHealthAsync_SeveralListeners_ReportsEachStateInData()
    {
        var result = await CheckAsync(Listener("First", KafkaListenerState.Waiting, TimeSpan.FromMinutes(1)),
                                      Listener("Second", KafkaListenerState.Busy, TimeSpan.FromSeconds(5)));

        Assert.Equal(2, result.Data.Count);
        Assert.StartsWith("Waiting since 2026-12-03T11:59:00", (string)result.Data["First"]);
        Assert.StartsWith("Busy since 2026-12-03T11:59:55", (string)result.Data["Second"]);
    }

    private FakeKafkaListener Listener(string name, KafkaListenerState state, TimeSpan inStateFor)
    {
        return new FakeKafkaListener(name, state, _time.GetUtcNow() - inStateFor);
    }

    private Task<HealthCheckResult> CheckAsync(params IHostedService[] hostedServices)
    {
        var settings = Options.Create(new KafkaListenerHealthSettings { MaxBusyTime = MaxBusyTime });
        var check = new KafkaListenersHealthCheck(hostedServices, settings, _time);

        return check.CheckHealthAsync(new HealthCheckContext());
    }
}
