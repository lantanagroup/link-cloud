using LantanaGroup.Link.Census.Listeners;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IntegrationTests.Census;

/// <summary>
/// Runs Census's real Program.cs far enough to see what it registers, so a Cerner retry subscription lost
/// in a merge fails here instead of at startup.
/// </summary>
/// <remarks>
/// The host is stopped as soon as the service collection is complete, before anything is built or started,
/// so nothing connects to SQL Server, Kafka or App Configuration.
/// </remarks>
[Trait("Category", "IntegrationTests")]
public class CensusProgramWiringTests
{
    [Fact]
    public void Program_Registers_CernerPatientsAcquiredRetryTopic()
    {
        var services = CaptureCensusServices();

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) &&
                                       d.ImplementationType == typeof(RetryListener));

        var retrySettings = services
            .Where(d => d.ServiceType == typeof(RetryListenerSettings))
            .Select(d => d.ImplementationInstance)
            .OfType<RetryListenerSettings>()
            .Single();
        Assert.Contains("CernerPatientsAcquired-Retry", retrySettings.Topics);
        Assert.Contains("PatientListsAcquired-Retry", retrySettings.Topics);
        Assert.Contains("ADTAcquired-Retry", retrySettings.Topics);
    }

    /// <summary>
    /// LEGLINK-1342: Census's audited endpoints fail on every request without the shared mechanism,
    /// and publish Update events with no property changes without its interceptor.
    /// </summary>
    /// <remarks>
    /// This sees the registrations only. Whether the interceptor is also handed to the context's
    /// options is decided when a context is built, which this test never does.
    /// </remarks>
    [Fact]
    public void Program_Registers_TheSharedAuditMechanism()
    {
        var services = CaptureCensusServices();

        Assert.Contains(services, d => d.ServiceType == typeof(AuditRecorder));
        Assert.Contains(services, d => d.ServiceType == typeof(AuditPropertyChangeInterceptor));
    }

    private static IReadOnlyList<ServiceDescriptor> CaptureCensusServices()
    {
        IReadOnlyList<ServiceDescriptor>? captured = null;

        // Any public Census type locates the entry point; Census's top-level Program is not visible here.
        // Development supplies the connection string RegisterServices requires. The host never starts, so
        // that string is never opened.
        using var factory = new WebApplicationFactory<CernerPatientsAcquiredListener>()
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
                "Census's Program.cs failed before its services could be captured.",
                exception);
        }

        Assert.NotNull(captured);

        return captured;
    }

    private sealed class ServicesCapturedException : Exception
    {
    }
}
