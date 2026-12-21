using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Jobs;
using LantanaGroup.Link.Report.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IntegrationTests.Report;

/// <summary>
/// Runs Report's real Program.cs far enough to see what it registers, so a retention registration lost in a
/// merge, or moved behind RetryScheduleService, fails here instead of at startup.
/// </summary>
/// <remarks>
/// The host is stopped as soon as the service collection is complete, before anything is built or started,
/// so nothing connects to SQL Server, Kafka or App Configuration.
/// </remarks>
[Trait("Category", "IntegrationTests")]
public class ReportProgramWiringTests
{
    [Fact]
    public void Program_Registers_RetentionWorkerAndReconciler()
    {
        var services = CaptureReportServices();

        Assert.Contains(services, d => d.ServiceType == typeof(IRetentionCheckWorker));
        Assert.Contains(services, d => d.ServiceType == typeof(IRetentionScheduleReconciler));
    }

    [Fact]
    public void Program_Registers_RetentionCheckCompleteListenerAndItsRetryTopic()
    {
        var services = CaptureReportServices();

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) &&
                                       d.ImplementationType == typeof(RetentionCheckCompleteListener));

        var retrySettings = services
            .Where(d => d.ServiceType == typeof(RetryListenerSettings))
            .Select(d => d.ImplementationInstance)
            .OfType<RetryListenerSettings>()
            .Single();
        Assert.Contains("RetentionCheckComplete-Retry", retrySettings.Topics);
    }

    // The listener's own dependencies are checked too: one that is missing stops Report from starting.
    [Fact]
    public void Program_Registers_RetentionCheckRequestedListenerItsRetryTopicAndWhatItNeeds()
    {
        var services = CaptureReportServices();

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) &&
                                       d.ImplementationType == typeof(RetentionCheckRequestedListener));

        var retrySettings = services
            .Where(d => d.ServiceType == typeof(RetryListenerSettings))
            .Select(d => d.ImplementationInstance)
            .OfType<RetryListenerSettings>()
            .Single();
        Assert.Contains("RetentionCheckRequested-Retry", retrySettings.Topics);

        IServiceCollection collection = new ServiceCollection();
        foreach (var descriptor in services)
        {
            collection.Add(descriptor);
        }

        using var provider = collection.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.NotNull(ActivatorUtilities.CreateInstance<RetentionCheckRequestedListener>(scope.ServiceProvider));
        Assert.IsType<ReportRetentionScrubber>(scope.ServiceProvider.GetRequiredService<IReportRetentionScrubber>());
    }

    [Fact]
    public void Program_Registers_WhatTheRetentionControllersNeed()
    {
        var services = CaptureReportServices();

        Assert.Contains(services, d => d.ServiceType == typeof(IManualRetentionRun));
        Assert.Contains(services, d => d.ServiceType == typeof(IRetentionRunQuery));
        Assert.Contains(services, d => d.ServiceType == typeof(IRetentionRunLock));
        Assert.Contains(services, d => d.ServiceType == typeof(IRetentionCleanupRequester));
        Assert.Contains(services, d => d.ServiceType == typeof(RetentionCheckSettings));
    }

    [Fact]
    public void Program_Registers_RollupHostedServiceBeforeRetryScheduleService()
    {
        var hostedServices = CaptureReportServices()
            .Where(descriptor => descriptor.ServiceType == typeof(IHostedService))
            .Select(descriptor => descriptor.ImplementationType)
            .ToList();

        var rollup = hostedServices.IndexOf(typeof(ReportScheduleStatusRollupHostedService));
        var retry = hostedServices.IndexOf(typeof(RetryScheduleService));
        Assert.True(rollup >= 0 && rollup < retry);
    }

    [Fact]
    public void Program_Registers_RetentionHostedServiceBeforeRetryScheduleService()
    {
        var hostedServices = CaptureReportServices()
            .Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType)
            .ToList();

        var retention = hostedServices.IndexOf(typeof(RetentionScheduleHostedService));
        var retry = hostedServices.IndexOf(typeof(RetryScheduleService));

        Assert.True(retention >= 0, "RetentionScheduleHostedService is not registered.");
        Assert.True(retry >= 0, "RetryScheduleService is not registered.");
        Assert.True(retention < retry,
                    "RetentionScheduleHostedService must be registered before RetryScheduleService.");
    }

    // Startup resolves both of these, and the schedule search needs them on every request, so a missing
    // registration stops Report from starting at all.
    [Fact]
    public void Program_Registers_StuckReportSettingsAndTheClock()
    {
        var services = CaptureReportServices();

        Assert.Contains(services, d => d.ServiceType == typeof(StuckReportSettings));
        Assert.Contains(services, d => d.ServiceType == typeof(TimeProvider));
    }

    private static IReadOnlyList<ServiceDescriptor> CaptureReportServices()
    {
        IReadOnlyList<ServiceDescriptor>? captured = null;

        // Any public Report type locates the entry point; Report's top-level Program is not visible here.
        // Pinned rather than taken from the machine running the tests: under Production, Report's startup
        // requires Redis for its pipeline abort registry and throws before the services can be captured.
        using var factory = new WebApplicationFactory<RetentionCheckJob>()
            .WithWebHostBuilder(builder => builder
                .UseEnvironment(Environments.Development)
                .ConfigureTestServices(services =>
                {
                    captured = services.ToList();
                    throw new ServicesCapturedException();
                }));

        var exception = Record.Exception(() => factory.Services);

        // Anything other than our own stop means Program.cs failed first; show that failure, not a null.
        if (exception is not ServicesCapturedException)
        {
            throw new InvalidOperationException(
                "Report's Program.cs failed before its services could be captured.",
                exception);
        }

        Assert.NotNull(captured);

        return captured;
    }

    private sealed class ServicesCapturedException : Exception
    {
    }
}
