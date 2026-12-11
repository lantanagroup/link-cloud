using Confluent.Kafka;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Jobs;
using LantanaGroup.Link.Report.Listeners;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Quartz;
using ServiceTests.TestHelpers;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class ReportScheduleCommitRetryTests(ReportSqlServerIntegrationTestFixture fixture)
{
    [Fact]
    public async Task CreateEntries_UpdatePatientStatus_AndRollUpSchedule_WithSqlRetriesEnabled()
    {
        using var scope = fixture.ScopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var schedules = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
        var entries = scope.ServiceProvider.GetRequiredService<IReportEntryManager>();
        var schedule = await schedules.AddAsync(new ReportScheduleModel
        {
            FacilityId = Guid.NewGuid().ToString(), ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow, EndOfReportPeriodJobHasRun = true, ReportTypes = ["test-report-type"]
        }, CancellationToken.None);
        var entry = new ReportEntryModel { ReportScheduleId = schedule.Id, FacilityId = schedule.FacilityId, PatientId = "patient" };
        await entries.AddRangeAsync([entry], CancellationToken.None);
        Assert.NotEqual(Guid.Empty, entry.Id);
        Assert.Equal(1, await context.ReportScheduleStatusRefreshRequest.CountAsync(row => row.ReportScheduleId == schedule.Id));

        await new ReportStatusManager(context, schedules).UpdateReportEntryStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(), PatientId = entry.PatientId, CorrelationId = "correlation",
            Status = PatientReportingStatus.InitialEvaluation, IsSuccess = true, Reportable = false, Timestamp = DateTimeOffset.UtcNow
        }, CancellationToken.None);
        Assert.Equal(PatientReportingStatus.NotReportable, await context.ReportEntry.AsNoTracking().Where(row => row.Id == entry.Id)
            .Select(row => row.PatientReportingStatus).SingleAsync());
        Assert.Equal(2, await context.ReportScheduleStatusRefreshRequest.CountAsync(row => row.ReportScheduleId == schedule.Id));

        await new ReportScheduleStatusRollupJob(context, NullLogger<ReportScheduleStatusRollupJob>.Instance)
            .Execute(Mock.Of<IJobExecutionContext>());
        Assert.False(await context.ReportScheduleStatusRefreshRequest.AnyAsync(row => row.ReportScheduleId == schedule.Id));
        Assert.Equal(ReportStatus.Completed, await context.ReportSchedule.AsNoTracking().Where(row => row.Id == schedule.Id)
            .Select(row => row.ReportStatus).SingleAsync());
    }

    [Fact]
    public async Task ReportScheduledRedelivery_AfterLostCommitAcknowledgement_EnsuresOneCloseJob()
    {
        var quartz = new Mock<IQuartzJobHelper>();
        var transient = new Mock<ITransientExceptionHandler<ReportScheduledListener, string, ReportScheduledValue>>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<ReportScheduledListener, string, ReportScheduledValue>>();
        var failure = new FailFirstCommit(beforeCommit: false);
        var reportId = Guid.NewGuid();
        var facilityId = Guid.NewGuid().ToString();
        var endDate = DateTimeOffset.UtcNow.AddDays(1);
        var enqueueJob = quartz.SetupSequence(helper => helper.ScheduleJob<EndOfReportPeriodJob>(
            It.Is<IDictionary<string, object>>(data => Equals(data["ReportScheduleId"], reportId)), endDate,
            reportId.ToString(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()));
        enqueueJob.Returns(Task.CompletedTask).Throws(new ObjectAlreadyExistsException("Close job already scheduled."));

        var services = new ServiceCollection();
        services.AddDbContext<ReportDbContext>(options => options
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry()).AddInterceptors(failure));
        services.AddScoped<IReportScheduledManager>(sp => new ReportScheduledManager(sp.GetRequiredService<ReportDbContext>(),
            NullLogger<ReportScheduledManager>.Instance, quartz.Object, sp.GetRequiredService<IReportPopulationManager>()));
        services.AddScoped<IReportPopulationManager>(sp => new ReportPopulationManager(sp.GetRequiredService<ReportDbContext>(),
            NullLogger<ReportPopulationManager>.Instance));
        services.AddSingleton(Mock.Of<ITenantApiService>());
        await using var provider = services.BuildServiceProvider();
        var listener = new ReportScheduledListener(NullLogger<ReportScheduledListener>.Instance,
            Mock.Of<IKafkaConsumerFactory<string, ReportScheduledValue>>(), quartz.Object, transient.Object, deadLetter.Object,
            provider.GetRequiredService<IServiceScopeFactory>(), new BlobStorageService(Options.Create(new BlobStorageSettings())),
            new ServiceInformation(), Mock.Of<IExceptionLogger<ReportScheduledListener>>());
        var message = new ConsumeResult<string, ReportScheduledValue>
        {
            Message = new Message<string, ReportScheduledValue>
            {
                Key = facilityId,
                Value = new ReportScheduledValue
                {
                    ReportTrackingId = reportId, StartDate = endDate.AddDays(-2), EndDate = endDate,
                    Frequency = Frequency.Monthly, ReportTypes = ["test-report-type"]
                }
            }
        };

        await listener.ProcessMessageAsync(message, CancellationToken.None);
        await listener.ProcessMessageAsync(message, CancellationToken.None);
        await listener.ProcessMessageAsync(message, CancellationToken.None);

        transient.Verify(handler => handler.HandleException(message, It.Is<TransientException>(e => e.InnerException is TimeoutException), facilityId), Times.Once);
        transient.Verify(handler => handler.HandleException(message, It.IsAny<Exception>(), facilityId), Times.Never);
        deadLetter.Verify(handler => handler.HandleException(message, It.IsAny<DeadLetterException>(), facilityId), Times.Never);
        quartz.Verify(helper => helper.ScheduleJob<EndOfReportPeriodJob>(It.IsAny<IDictionary<string, object>>(), endDate,
            reportId.ToString(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.Equal(1, failure.AttemptCount);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task CreateWithGeneratedId_TransientCommitFailure_ReturnsTheOneCommittedSchedule(
        bool beforeCommit, bool requestStatusRefresh, bool preallocateId)
    {
        var interceptor = new FailFirstCommit(beforeCommit);
        var options = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(interceptor)
            .Options;
        await using var context = new ReportDbContext(options);
        var manager = new ReportScheduledManager(context, NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(context, NullLogger<ReportPopulationManager>.Instance));
        var model = new ReportScheduleModel
        {
            FacilityId = Guid.NewGuid().ToString(),
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow,
            ReportTypes = ["test-report-type"]
        };

        if (preallocateId)
        {
            // The ad hoc listener assigns the ID before constructing the storage path and patient entries.
            model.EnsureCreationId();
            var generatedId = model.Id;
            Assert.NotEqual(Guid.Empty, generatedId);
            model.EnsureCreationId();
            Assert.Equal(generatedId, model.Id);
        }

        var result = requestStatusRefresh
            ? await manager.AddWithStatusRefreshAsync(model, CancellationToken.None)
            : await manager.AddAsync(model, CancellationToken.None);

        Assert.Equal(beforeCommit ? 2 : 1, interceptor.AttemptCount);
        Assert.NotEqual(Guid.Empty, result.Id);
        if (preallocateId)
            Assert.Equal(model.Id, result.Id);

        await using var readContext = new ReportDbContext(options);
        var schedule = await readContext.ReportSchedule.Include(item => item.ReportTypes)
            .SingleAsync(item => item.FacilityId == model.FacilityId);
        Assert.Equal(result.Id, schedule.Id);
        Assert.Equal(requestStatusRefresh ? 1 : 0, await readContext.ReportScheduleStatusRefreshRequest
            .CountAsync(request => request.ReportScheduleId == schedule.Id));
        Assert.Equal("test-report-type", Assert.Single(schedule.ReportTypes).ReportType);
        var population = await readContext.ReportPopulation.Include(item => item.GroupPopulations)
            .SingleAsync(item => item.FacilityId == model.FacilityId);
        Assert.Equal(schedule.Id, population.ReportScheduleId);
        Assert.Equal("initial-population", Assert.Single(population.GroupPopulations).PopulationId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateWithSuppliedId_TransientCommitFailure_SurfacesErrorWithoutReplay(bool beforeCommit, bool requestStatusRefresh)
    {
        var interceptor = new FailFirstCommit(beforeCommit);
        var options = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(interceptor).Options;
        await using var context = new ReportDbContext(options);
        var manager = new ReportScheduledManager(context, NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(context, NullLogger<ReportPopulationManager>.Instance));
        var model = new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = Guid.NewGuid().ToString(),
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow,
            ReportTypes = ["test-report-type"]
        };

        var suppliedId = model.Id;
        model.EnsureCreationId();
        Assert.Equal(suppliedId, model.Id);

        await Assert.ThrowsAsync<TimeoutException>(() => requestStatusRefresh
            ? manager.AddWithStatusRefreshAsync(model, CancellationToken.None)
            : manager.AddAsync(model, CancellationToken.None));

        Assert.Equal(1, interceptor.AttemptCount);
        await using var readContext = new ReportDbContext(options);
        Assert.Equal(!beforeCommit, await readContext.ReportSchedule.AnyAsync(schedule => schedule.Id == model.Id));
        Assert.Equal(beforeCommit ? 0 : 1, await readContext.ReportPopulation.CountAsync(population => population.ReportScheduleId == model.Id));
        Assert.Equal(!beforeCommit && requestStatusRefresh ? 1 : 0, await readContext.ReportScheduleStatusRefreshRequest
            .CountAsync(request => request.ReportScheduleId == model.Id));
    }

    [Fact]
    public async Task AddWithStatusRefreshAsync_RolledBackCreateCannotClaimAnotherWritersSchedule()
    {
        var model = new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = Guid.NewGuid().ToString(),
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow,
            ReportTypes = ["test-report-type"]
        };
        var otherOptions = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry()).Options;
        var interceptor = new FailFirstCommit(beforeCommit: true, async token =>
        {
            await using var otherContext = new ReportDbContext(otherOptions);
            var otherManager = new ReportScheduledManager(otherContext, NullLogger<ReportScheduledManager>.Instance,
                Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(otherContext, NullLogger<ReportPopulationManager>.Instance));
            await otherManager.AddAsync(model, token);
        });
        var options = new DbContextOptionsBuilder<ReportDbContext>(otherOptions).AddInterceptors(interceptor).Options;
        await using var context = new ReportDbContext(options);
        var manager = new ReportScheduledManager(context, NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(context, NullLogger<ReportPopulationManager>.Instance));

        await Assert.ThrowsAsync<TimeoutException>(() => manager.AddWithStatusRefreshAsync(model, CancellationToken.None));

        Assert.Equal(1, interceptor.AttemptCount);
        await using var readContext = new ReportDbContext(otherOptions);
        Assert.Equal(1, await readContext.ReportSchedule.CountAsync(schedule => schedule.Id == model.Id));
        Assert.False(await readContext.ReportScheduleStatusRefreshRequest.AnyAsync(request => request.ReportScheduleId == model.Id));
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_LostCommitAcknowledgementWithoutVerification_DoesNotReplay()
    {
        var interceptor = new FailFirstCommit(beforeCommit: false);
        var options = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(interceptor)
            .Options;
        await using var context = new ReportDbContext(options);
        var facilityId = Guid.NewGuid().ToString();

        await Assert.ThrowsAsync<TimeoutException>(() => context.ExecuteInTransactionAsync(async token =>
        {
            context.ReportSchedule.Add(new ReportSchedule
            {
                Id = Guid.NewGuid(),
                FacilityId = facilityId,
                CreateDate = DateTime.UtcNow,
                ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
                ReportEndDate = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync(token);
        }));

        Assert.Equal(1, interceptor.AttemptCount);
        Assert.Equal(1, await context.ReportSchedule.CountAsync(item => item.FacilityId == facilityId));
    }
}
