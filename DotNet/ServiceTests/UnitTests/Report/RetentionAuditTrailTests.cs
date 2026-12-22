using Confluent.Kafka;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UnitTests.Shared.Auditing;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers how a cleanup's audit events reach the shared publisher: under Report's name, in order, and without
/// ever throwing back at a change that is already committed.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionAuditTrailTests
{
    [Fact]
    public async Task WriteAsync_Events_PublishesEachInOrderUnderTheServiceName()
    {
        var publisher = new FakeAuditPublisher();
        var trail = Trail(publisher, new FakeAuditMetrics());
        var first = new AuditEventMessage { Resource = "RetentionCleanup", ResourceId = "1" };
        var second = new AuditEventMessage { Resource = "Report", ResourceId = "2" };

        await trail.WriteAsync([first, second], CancellationToken.None);

        Assert.Equal([first, second], publisher.Published);
        Assert.All(publisher.Published, e => Assert.Equal("Report", e.ServiceName));
    }

    [Fact]
    public async Task WriteAsync_NoConfigName_FallsBackToTheServiceName()
    {
        var publisher = new FakeAuditPublisher();
        var trail = new RetentionAuditTrail(publisher,
                                            new FakeAuditMetrics(),
                                            new ServiceInformation { ServiceName = "Link Report Service" },
                                            NullLogger<RetentionAuditTrail>.Instance);

        await trail.WriteAsync([new AuditEventMessage()], CancellationToken.None);

        Assert.Equal("Link Report Service", Assert.Single(publisher.Published).ServiceName);
    }

    [Fact]
    public async Task WriteAsync_NoEvents_PublishesNothing()
    {
        var publisher = new FakeAuditPublisher();

        await Trail(publisher, new FakeAuditMetrics()).WriteAsync([], CancellationToken.None);

        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task WriteAsync_PublisherFailsOutright_CountsTheEventAndCarriesOn()
    {
        var publisher = new FailingOncePublisher();
        var metrics = new FakeAuditMetrics();
        var lost = new AuditEventMessage { Resource = "RetentionCleanup" };
        var delivered = new AuditEventMessage { Resource = "Report" };

        await Trail(publisher, metrics).WriteAsync([lost, delivered], CancellationToken.None);

        Assert.Equal(["RetentionCleanup"], metrics.Failures);
        Assert.Equal([delivered], publisher.Published);
    }

    [Fact]
    public void Registration_SharedAuditingAsReportRegistersIt_ResolvesTheTrailInAScope()
    {
        // What Program.cs registers for the trail, on top of what Report already has: its service
        // information and its audit producer. The publisher is scoped, so the trail must be too. The
        // context is never opened, so the connection string is not used.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddSingleton(new ServiceInformation { ServiceName = "Link Report Service", ServiceConfigName = "Report" });
        services.AddSingleton(Mock.Of<IProducer<string, AuditEventMessage>>());
        services.AddLinkAuditing<ReportDbContext>();
        services.AddDbContext<ReportDbContext>((sp, options) =>
            options.UseSqlServer("Server=unused;Database=unused").AddLinkAuditInterceptor(sp));
        services.AddScoped<IRetentionAuditTrail, RetentionAuditTrail>();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        Assert.IsType<RetentionAuditTrail>(scope.ServiceProvider.GetRequiredService<IRetentionAuditTrail>());
        Assert.IsType<KafkaAuditPublisher>(scope.ServiceProvider.GetRequiredService<IAuditPublisher>());

        // Registered with its context, as every service with one is, so the interceptor is attached.
        var interceptors = scope.ServiceProvider.GetRequiredService<DbContextOptions<ReportDbContext>>()
            .FindExtension<CoreOptionsExtension>()?.Interceptors?.ToList() ?? [];
        Assert.Single(interceptors.OfType<AuditPropertyChangeInterceptor>());
        Assert.IsType<ReportDbContext>(scope.ServiceProvider.GetRequiredService<DbContext>());
    }

    private static RetentionAuditTrail Trail(IAuditPublisher publisher, FakeAuditMetrics metrics)
    {
        return new RetentionAuditTrail(publisher,
                                       metrics,
                                       new ServiceInformation
                                       {
                                           ServiceName = "Link Report Service",
                                           ServiceConfigName = "Report"
                                       },
                                       NullLogger<RetentionAuditTrail>.Instance);
    }

    // The shared publisher never throws; this stands in for one that breaks that contract.
    private sealed class FailingOncePublisher : IAuditPublisher
    {
        private bool _failed;

        public List<AuditEventMessage> Published { get; } = [];

        public Task PublishAsync(AuditEventMessage message, CancellationToken cancellationToken)
        {
            if (!_failed)
            {
                _failed = true;
                throw new InvalidOperationException("publisher failed");
            }

            Published.Add(message);
            return Task.CompletedTask;
        }
    }
}
