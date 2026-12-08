using System.Net;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Listeners;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// Covers the liveness endpoint end to end in a test host: it runs only the listener check, so a database outage
/// fails <c>/health</c> but not liveness, while a stuck or failed listener fails both.
/// </summary>
[Trait("Category", "UnitTests")]
public class KafkaListenerHealthCheckExtensionsTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task MapLivenessHealthChecks_DatabaseUnhealthy_LivenessHealthyAndHealthUnhealthy()
    {
        var listener = new FakeKafkaListener("Idle", KafkaListenerState.Waiting, _time.GetUtcNow());
        await using var app = await StartAsync(listener, databaseHealthy: false);
        using var client = app.GetTestClient();

        var live = await client.GetAsync(KafkaListenerHealthCheckExtensions.LivenessPath);
        var health = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
    }

    [Fact]
    public async Task MapLivenessHealthChecks_ListenerFailed_LivenessAndHealthUnhealthy()
    {
        var listener = new FakeKafkaListener("Broken", KafkaListenerState.Failed, _time.GetUtcNow());
        await using var app = await StartAsync(listener, databaseHealthy: true);
        using var client = app.GetTestClient();

        var live = await client.GetAsync(KafkaListenerHealthCheckExtensions.LivenessPath);
        var health = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
    }

    [Fact]
    public async Task AddKafkaListenersHealthCheck_MaxBusyTimeConfigured_UsesTheConfiguredLimit()
    {
        var listener = new FakeKafkaListener("Slow", KafkaListenerState.Busy, _time.GetUtcNow().AddSeconds(-6));
        var configuration = new Dictionary<string, string?> { ["KafkaListenerHealth:MaxBusyTime"] = "PT5S" };
        await using var app = await StartAsync(listener, databaseHealthy: true, configuration);
        using var client = app.GetTestClient();

        var live = await client.GetAsync(KafkaListenerHealthCheckExtensions.LivenessPath);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, live.StatusCode);
        Assert.Contains("Slow on topic SlowTopic", await live.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AddKafkaListenersHealthCheck_MaxBusyTimeNotConfigured_DefaultsToTenMinutes()
    {
        var listener = new FakeKafkaListener("Slow", KafkaListenerState.Busy, _time.GetUtcNow().AddMinutes(-9));
        await using var app = await StartAsync(listener, databaseHealthy: true);
        using var client = app.GetTestClient();

        var live = await client.GetAsync(KafkaListenerHealthCheckExtensions.LivenessPath);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    [Theory]
    [InlineData("PT0S")]
    [InlineData("-PT5M")]
    [InlineData("00:10:00")]
    [InlineData("ten minutes")]
    [InlineData("")]
    public async Task AddKafkaListenersHealthCheck_MaxBusyTimeNotAPositiveIsoDuration_FailsAtStartup(string value)
    {
        var listener = new FakeKafkaListener("Idle", KafkaListenerState.Waiting, _time.GetUtcNow());
        var configuration = new Dictionary<string, string?> { ["KafkaListenerHealth:MaxBusyTime"] = value };

        var thrown = await Assert.ThrowsAsync<OptionsValidationException>(
            () => StartAsync(listener, databaseHealthy: true, configuration));

        Assert.Contains("MaxBusyTime", thrown.Message);
    }

    private async Task<WebApplication> StartAsync(FakeKafkaListener listener,
                                                  bool databaseHealthy,
                                                  Dictionary<string, string?>? configuration = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(configuration ?? []);

        builder.Services.AddSingleton<TimeProvider>(_time);
        builder.Services.AddSingleton<IHostedService>(listener);
        builder.Services
            .AddHealthChecks()
            .AddCheck("Database",
                      () => databaseHealthy ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("down"))
            .AddKafkaListenersHealthCheck(builder.Configuration);

        var app = builder.Build();
        app.MapHealthChecks("/health");
        app.MapLivenessHealthChecks(WriteDescriptionsAsync);

        try
        {
            await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return app;
    }

    private static Task WriteDescriptionsAsync(HttpContext context, HealthReport report)
    {
        var descriptions = report.Entries.Select(entry => $"{entry.Key}: {entry.Value.Description}");
        return context.Response.WriteAsync(string.Join(Environment.NewLine, descriptions));
    }
}
