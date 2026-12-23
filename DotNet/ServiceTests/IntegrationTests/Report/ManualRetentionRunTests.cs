using System.Data.Common;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report;

/// <summary>
/// Runs manual retention runs against real SQL Server: what they record, when a second one is refused, the lock
/// that decides between two at once, and the history they leave.
/// </summary>
/// <remarks>
/// The collection shares one database. A run selects every facility's reports, so each test works in its own
/// year of the 1600s, older than any other test's reports, and leaves none at None. The refusal rule looks at
/// every cleanup, so each test first settles whatever earlier tests left pending.
/// </remarks>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class ManualRetentionRunTests
{
    private const string FacilityId = "manual-retention-facility";

    private static readonly string[] Services = ["Report", "MeasureEval"];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RecordingRetentionAuditTrail _auditTrail = new();

    public ManualRetentionRunTests(ReportSqlServerIntegrationTestFixture fixture)
    {
        _scopeFactory = fixture.ScopeFactory;
    }

    [Fact]
    public async Task RequestAsync_MoreReportsThanTheCap_RecordsOneManualRunForTheUser()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1601);
        var reports = await SeedReportsAsync(5, now.AddDays(-2));
        var publisher = new RecordingPublisher();

        var result = await RequestAsync(now, publisher, cap: 2);

        Assert.Equal(ManualRetentionRunStatus.Started, result.Status);
        Assert.Equal(new RetentionRunOutcome(3, 5, 0), result.Outcome);
        Assert.Equal(3, publisher.Published.Count);
        Assert.All(publisher.Published, p => Assert.Equal(RetentionInitiatedBy.Manual, p.InitiatedBy));

        using var scope = _scopeFactory.CreateScope();
        var cleanups = await Context(scope).RetentionCleanup
            .AsNoTracking()
            .Include(c => c.Reports)
            .Where(c => c.RunId == result.Run!.RunId)
            .ToListAsync();
        Assert.Equal(3, cleanups.Count);
        Assert.Equal(reports.Order(), cleanups.SelectMany(c => c.Reports).Select(r => r.ReportScheduleId).Order());
        Assert.All(cleanups, c =>
        {
            Assert.Equal(RetentionInitiatedBy.Manual, c.InitiatedBy);
            Assert.Equal("user-1", c.InitiatedByUserId);
            Assert.Equal("Pat Admin", c.InitiatedByUserName);
            Assert.Equal(now.AddDays(-1), c.CutoffDateTime);
        });

        // One request event per cleanup, in the name of the person who asked for the run.
        var cleanupIds = cleanups.Select(c => c.Id.ToString()).ToHashSet();
        var requested = _auditTrail.Written.Where(e => cleanupIds.Contains(e.CorrelationId!)).ToList();
        Assert.Equal(3, requested.Count);
        Assert.All(requested, e =>
        {
            Assert.Equal(AuditEventType.Create, e.Action);
            Assert.Equal(RetentionAuditEvents.CleanupResource, e.Resource);
            Assert.Equal("user-1", e.UserId);
            Assert.Equal("Pat Admin", e.User);
            Assert.Null(e.FacilityId);
            Assert.Contains("requested: trigger Manual; mode Scrub;", e.Notes);
        });
    }

    [Fact]
    public async Task RequestAsync_NothingEligible_RecordsNothing()
    {
        await SettleEarlierTestsAsync();

        var result = await RequestAsync(Now(1600), new RecordingPublisher());

        Assert.Equal(ManualRetentionRunStatus.NothingEligible, result.Status);
        using var scope = _scopeFactory.CreateScope();
        Assert.False(await Context(scope).RetentionCleanup.AnyAsync(c => c.RunId == result.Run!.RunId));
    }

    [Fact]
    public async Task RequestAsync_EarlierRunStillPending_IsRefusedUntilEveryServiceReplied()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1611);
        await SeedReportsAsync(2, now.AddDays(-2));
        var publisher = new RecordingPublisher();
        var first = await RequestAsync(now, publisher);
        var request = Assert.Single(publisher.Published);

        var whilePending = await RequestAsync(now.AddMinutes(1), publisher);

        // The cleanup is now Failed, but MeasureEval still works on it.
        await ApplyAsync(request, "Report", now.AddMinutes(2), RetentionResultStatus.Failed);
        var afterOneFailure = await RequestAsync(now.AddMinutes(3), publisher);

        await ApplyAsync(request, "MeasureEval", now.AddMinutes(4), RetentionResultStatus.Completed);
        var afterEveryReply = await RequestAsync(now.AddMinutes(5), publisher);

        Assert.Equal(ManualRetentionRunStatus.Refused, whilePending.Status);
        Assert.Equal(new ActiveRetentionRun(first.Run!.RunId, now), whilePending.ActiveRun);
        Assert.Equal(ManualRetentionRunStatus.Refused, afterOneFailure.Status);
        Assert.Equal(first.Run.RunId, afterOneFailure.ActiveRun!.RunId);

        // The failed reports stay PendingDeletion, so a new run does not pick them up.
        Assert.Equal(ManualRetentionRunStatus.NothingEligible, afterEveryReply.Status);
        Assert.Single(publisher.Published);
    }

    [Fact]
    public async Task RequestAsync_PendingServiceNoLongerConfigured_IsNotRefused()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1616);
        await SeedReportsAsync(1, now.AddDays(-2));
        var publisher = new RecordingPublisher();
        var first = await RequestAsync(now, publisher);
        await ApplyAsync(Assert.Single(publisher.Published),
                         "Report",
                         now.AddMinutes(1),
                         RetentionResultStatus.Completed);
        var withoutMeasureEval = Participants("Report", "Report");

        var stillConfigured = await RequestAsync(now.AddMinutes(2), publisher);
        var invalidList = await RequestAsync(now.AddMinutes(3), publisher, participants: Participants("Report", null));
        var removed = await RequestAsync(now.AddMinutes(4), publisher, participants: withoutMeasureEval);

        Assert.Equal(ManualRetentionRunStatus.Refused, stillConfigured.Status);
        Assert.Equal(ManualRetentionRunStatus.Refused, invalidList.Status);
        Assert.Equal(ManualRetentionRunStatus.NothingEligible, removed.Status);

        // The history agrees with the refusals, and still shows that MeasureEval never answered.
        var configured = await FindAsync(first.Run!.RunId);
        Assert.True(configured!.IsActive);
        var activeCleanup = Assert.Single(configured.Cleanups);
        Assert.True(activeCleanup.IsActive);
        Assert.Equal(["MeasureEval"], activeCleanup.Services.Where(s => s.IsActive).Select(s => s.ServiceName));

        var run = await FindAsync(first.Run.RunId, withoutMeasureEval);
        Assert.False(run!.IsActive);
        Assert.Equal(RetentionCleanupStatus.InProgress, run.Status);
        var cleanup = Assert.Single(run.Cleanups);
        Assert.False(cleanup.IsActive);
        Assert.DoesNotContain(cleanup.Services, s => s.IsActive);
        Assert.Equal(1, cleanup.Services.Single(s => s.ServiceName == "MeasureEval").PendingCount);
    }

    [Fact]
    public async Task RequestAsync_OnePendingServiceStillConfigured_IsRefused()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1618);
        await SeedReportsAsync(1, now.AddDays(-2));
        await RequestAsync(now, new RecordingPublisher());

        // Neither service has replied, and only one of them has left the configuration.
        var result = await RequestAsync(now.AddMinutes(1),
                                        new RecordingPublisher(),
                                        participants: Participants("Report", "Report"));

        Assert.Equal(ManualRetentionRunStatus.Refused, result.Status);
    }

    [Fact]
    public async Task RequestAsync_SeveralAtOnce_StartsOnlyOne()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1621);
        var reports = await SeedReportsAsync(6, now.AddDays(-2));
        var publishers = Enumerable.Range(0, 4)
            .Select(_ => new RecordingPublisher())
            .ToList();

        var results = await Task.WhenAll(publishers
            .Select(p => Task.Run(() => RequestAsync(now, p, cap: 1))));

        var started = Assert.Single(results, r => r.Status == ManualRetentionRunStatus.Started);
        Assert.Equal(reports.Count, started.Outcome!.ReportCount);
        Assert.Equal(3, results.Count(r => r.Status == ManualRetentionRunStatus.Refused));
        Assert.Single(publishers, p => p.Published.Count > 0);
    }

    [Fact]
    public async Task TryAcquireAsync_AlreadyHeld_ReturnsNullUntilReleased()
    {
        var runLock = new RetentionRunLock(_scopeFactory);
        var held = await runLock.TryAcquireAsync(CancellationToken.None);
        Assert.NotNull(held);

        Assert.Null(await runLock.TryAcquireAsync(CancellationToken.None));

        await held.DisposeAsync();
        await using var next = await runLock.TryAcquireAsync(CancellationToken.None);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task FindAsync_RunWithSeveralCleanups_ReturnsEachServicesAnswer()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1631);
        await SeedReportsAsync(3, now.AddDays(-2));
        var publisher = new RecordingPublisher();
        var result = await RequestAsync(now, publisher, cap: 2);
        var large = publisher.Published.Single(p => p.Reports.Count == 2);
        var small = publisher.Published.Single(p => p.Reports.Count == 1);
        await ApplyAsync(large, "Report", now.AddMinutes(1), RetentionResultStatus.Completed);
        await ApplyAsync(large, "MeasureEval", now.AddMinutes(2), RetentionResultStatus.Failed);
        await ApplyAsync(small, "Report", now.AddMinutes(3), RetentionResultStatus.Completed);

        var run = await FindAsync(result.Run!.RunId);

        Assert.NotNull(run);
        Assert.Equal(RetentionCleanupStatus.Partial, run.Status);
        Assert.True(run.IsActive);
        Assert.Equal("P1D", run.Window);
        Assert.Equal(now, run.StartedDateTime);
        Assert.Null(run.CompletedDateTime);
        Assert.Equal(3, run.ReportCount);
        Assert.Equal(2, run.Cleanups.Count);

        var largeCleanup = run.Cleanups.Single(c => c.RetentionCleanupId.ToString() == large.RetentionCleanupId);
        Assert.Equal(["MeasureEval", "Report"], largeCleanup.Services.Select(s => s.ServiceName));
        var failed = largeCleanup.Services[0];
        Assert.Equal(RetentionCleanupStatus.Failed, failed.Status);
        Assert.Equal(2, failed.FailedCount);
        Assert.Equal(now.AddMinutes(2), failed.CompletedDateTime);
        Assert.Equal(2, failed.Failures.Count);
        Assert.All(failed.Failures, f =>
        {
            Assert.Equal(FacilityId, f.FacilityId);
            Assert.NotNull(f.ReportScheduleId);
            Assert.Equal("Delete failed.", f.ErrorMessage);
        });
        var completed = largeCleanup.Services[1];
        Assert.Equal(RetentionCleanupStatus.Completed, completed.Status);
        Assert.Equal(2, completed.CompletedCount);
        Assert.Equal(14, completed.RecordsAffected);
        Assert.Empty(completed.Failures);

        var smallCleanup = run.Cleanups.Single(c => c.RetentionCleanupId.ToString() == small.RetentionCleanupId);
        var pending = smallCleanup.Services.Single(s => s.ServiceName == "MeasureEval");
        Assert.Equal(RetentionCleanupStatus.InProgress, pending.Status);
        Assert.Equal(1, pending.PendingCount);
        Assert.Equal(0, pending.RecordsAffected);
        Assert.Null(pending.CompletedDateTime);
    }

    [Fact]
    public async Task FindAsync_EveryServiceCompleted_IsCompletedAtTheLastReply()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1641);
        await SeedReportsAsync(1, now.AddDays(-2));
        var publisher = new RecordingPublisher();
        var result = await RequestAsync(now, publisher);
        var request = Assert.Single(publisher.Published);
        await ApplyAsync(request, "Report", now.AddMinutes(1), RetentionResultStatus.Completed);
        await ApplyAsync(request, "MeasureEval", now.AddMinutes(2), RetentionResultStatus.Completed);

        var run = await FindAsync(result.Run!.RunId);

        Assert.NotNull(run);
        Assert.Equal(RetentionCleanupStatus.Completed, run.Status);
        Assert.False(run.IsActive);
        Assert.Equal(now.AddMinutes(2), run.CompletedDateTime);
    }

    [Fact]
    public async Task FindAsync_LastReplyArrivesBetweenItsQueries_DescribesOneMoment()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1646);
        await SeedReportsAsync(1, now.AddDays(-2));
        var publisher = new RecordingPublisher();
        var result = await RequestAsync(now, publisher);
        var request = Assert.Single(publisher.Published);
        await ApplyAsync(request, "Report", now.AddMinutes(1), RetentionResultStatus.Completed);
        var lastReply = new BeforeSecondQuery(
            () => ApplyAsync(request, "MeasureEval", now.AddMinutes(2), RetentionResultStatus.Completed));
        using var scope = _scopeFactory.CreateScope();
        await using var context = new ReportDbContext(new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(Context(scope).Database.GetConnectionString())
            .AddInterceptors(lastReply)
            .Options);

        var run = await new RetentionRunQuery(context, DefaultParticipants()).FindAsync(result.Run!.RunId);

        Assert.True(lastReply.HasRun);
        Assert.NotNull(run);
        Assert.Equal(RetentionCleanupStatus.InProgress, Assert.Single(run.Cleanups).Status);
        Assert.Equal(RetentionCleanupStatus.InProgress, run.Status);
        Assert.True(run.IsActive);
        Assert.Null(run.CompletedDateTime);
    }

    [Fact]
    public async Task FindAsync_InvalidParticipants_ReturnsAFailedRunWithItsReason()
    {
        await SettleEarlierTestsAsync();
        var now = Now(1651);
        var reports = await SeedReportsAsync(1, now.AddDays(-2));

        var result = await RequestAsync(now, new RecordingPublisher(), participants: Participants("Report", null));

        var run = await FindAsync(result.Run!.RunId);
        Assert.Equal(ManualRetentionRunStatus.Failed, result.Status);
        Assert.NotNull(run);
        Assert.Equal(RetentionCleanupStatus.Failed, run.Status);
        Assert.False(run.IsActive);
        var cleanup = Assert.Single(run.Cleanups);
        Assert.Equal(result.FailureReason, cleanup.FailureReason);
        Assert.Empty(cleanup.Services);

        await DeleteReportsAsync(reports);
    }

    [Fact]
    public async Task FindAsync_UnknownRun_ReturnsNull()
    {
        Assert.Null(await FindAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SearchAsync_EveryPage_ListsEachRunOnceNewestFirst()
    {
        await SettleEarlierTestsAsync();
        var runIds = new List<Guid>();
        foreach (var year in new[] { 1661, 1662, 1663 })
        {
            await SeedReportsAsync(2, Now(year).AddDays(-2));

            // Two cleanups for each run, so that a run split into several is still one row.
            var result = await RequestAsync(Now(year), new RecordingPublisher(), cap: 1);
            runIds.Add(result.Run!.RunId);
            await SettleEarlierTestsAsync();
        }

        using var scope = _scopeFactory.CreateScope();
        var query = new RetentionRunQuery(Context(scope), DefaultParticipants());
        var listed = new List<RetentionRunModel>();
        var pageNumber = 1;
        while (true)
        {
            var page = await query.SearchAsync(2, pageNumber++);
            if (page.Records.Count == 0)
            {
                Assert.Equal(listed.Count, page.Metadata.TotalCount);
                break;
            }

            listed.AddRange(page.Records);
        }

        Assert.Equal(listed.Count, listed.Select(r => r.RunId).Distinct().Count());
        Assert.Equal(listed.Select(r => r.StartedDateTime).OrderDescending(), listed.Select(r => r.StartedDateTime));
        var mine = listed.Where(r => runIds.Contains(r.RunId)).ToList();
        Assert.Equal(runIds.AsEnumerable().Reverse(), mine.Select(r => r.RunId));
        Assert.All(mine, r =>
        {
            Assert.Equal(RetentionInitiatedBy.Manual, r.InitiatedBy);
            Assert.Equal("Pat Admin", r.InitiatedByUserName);
            Assert.Equal(2, r.ReportCount);
        });

        Assert.Empty((await query.SearchAsync(100, int.MaxValue)).Records);
    }

    private static DateTimeOffset Now(int year)
    {
        return new DateTimeOffset(year, 6, 1, 2, 0, 5, TimeSpan.Zero);
    }

    private static ReportDbContext Context(IServiceScope scope)
    {
        return scope.ServiceProvider.GetRequiredService<ReportDbContext>();
    }

    // A null scope leaves the key out, which makes the list invalid.
    private static RetentionParticipants Participants(string service, string? scope)
    {
        return RetentionParticipants.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Retention:Participants:0:ServiceName"] = service,
                ["Retention:Participants:0:Scope"] = scope
            })
            .Build());
    }

    private static RetentionParticipants DefaultParticipants()
    {
        return RetentionParticipants.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(Services
                .SelectMany((service, i) => new Dictionary<string, string?>
                {
                    [$"Retention:Participants:{i}:ServiceName"] = service,
                    [$"Retention:Participants:{i}:Scope"] = "Report"
                }))
            .Build());
    }

    private async Task<ManualRetentionRunResult> RequestAsync(DateTimeOffset now,
                                                              RecordingPublisher publisher,
                                                              int cap = 25,
                                                              RetentionParticipants? participants = null)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = Context(scope);
        var timeProvider = new FakeTimeProvider(now);
        var settings = RetentionCheckSettings.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Retention:MaxReportsPerCleanup"] = cap.ToString()
            })
            .Build());
        var requester = new RetentionCleanupRequester(
            settings,
            new RetentionEligibilityQuery(context),
            new RetentionCleanupManager(context,
                                        participants ?? DefaultParticipants(),
                                        _auditTrail,
                                        timeProvider,
                                        NullLogger<RetentionCleanupManager>.Instance),
            publisher,
            timeProvider,
            NullLogger<RetentionCleanupRequester>.Instance);
        var run = new ManualRetentionRun(settings,
                                         new RetentionRunLock(_scopeFactory),
                                         new RetentionRunQuery(context, participants ?? DefaultParticipants()),
                                         requester,
                                         Mock.Of<IHostApplicationLifetime>(),
                                         timeProvider,
                                         NullLogger<ManualRetentionRun>.Instance);

        return await run.RequestAsync(new RetentionWindow { Unit = RetentionWindowUnit.Days, Count = 1 },
                                      "user-1",
                                      "Pat Admin",
                                      CancellationToken.None);
    }

    private async Task<RetentionRunDetailModel?> FindAsync(Guid runId, RetentionParticipants? participants = null)
    {
        using var scope = _scopeFactory.CreateScope();

        return await new RetentionRunQuery(Context(scope), participants ?? DefaultParticipants()).FindAsync(runId);
    }

    // Replies to the request as a participant would, with the same status for every report.
    private async Task ApplyAsync(RetentionCheckRequestedValue request,
                                  string serviceName,
                                  DateTimeOffset now,
                                  RetentionResultStatus status)
    {
        using var scope = _scopeFactory.CreateScope();
        var manager = new RetentionCleanupManager(Context(scope),
                                                  DefaultParticipants(),
                                                  _auditTrail,
                                                  new FakeTimeProvider(now),
                                                  NullLogger<RetentionCleanupManager>.Instance);

        var outcome = await manager.ApplyCompletionAsync(
            Guid.Parse(request.RetentionCleanupId),
            new RetentionCheckCompleteValue
            {
                RetentionCleanupId = request.RetentionCleanupId,
                ServiceName = serviceName,
                CompletedDateTime = now,
                Reports = request.Reports
                    .Select(r => new RetentionReportResult
                    {
                        ReportScheduleId = r.ReportScheduleId,
                        Status = status,
                        RecordsAffected = 7,
                        ErrorMessage = status == RetentionResultStatus.Failed ? "Delete failed." : null,
                        CompletedDateTime = now
                    })
                    .ToList()
            });

        Assert.Equal(RetentionCompletionOutcome.Applied, outcome);
    }

    private async Task SettleEarlierTestsAsync()
    {
        using var scope = _scopeFactory.CreateScope();

        await Context(scope).RetentionCleanupResult
            .Where(r => r.Status == RetentionCleanupResultStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.Status, RetentionCleanupResultStatus.Completed));
    }

    private async Task<List<Guid>> SeedReportsAsync(int count, DateTimeOffset completed)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = Context(scope);
        var ids = new List<Guid>();

        for (var i = 0; i < count; i++)
        {
            var schedule = new ReportSchedule
            {
                Id = Guid.NewGuid(),
                FacilityId = FacilityId,
                ReportStartDate = completed.AddMonths(-2),
                ReportEndDate = completed.AddMonths(-1),
                Frequency = Frequency.Monthly,
                Status = ScheduleStatus.Submitted,
                CreateDate = DateTime.UtcNow,
                CompletedDate = completed.AddMinutes(i)
            };

            context.ReportSchedule.Add(schedule);
            ids.Add(schedule.Id);
        }

        await context.SaveChangesAsync();

        return ids;
    }

    private async Task DeleteReportsAsync(List<Guid> ids)
    {
        using var scope = _scopeFactory.CreateScope();

        await Context(scope).ReportSchedule
            .Where(r => ids.Contains(r.Id))
            .ExecuteDeleteAsync();
    }

    /// <summary>
    /// Runs an action just before a context's second query.
    /// </summary>
    private sealed class BeforeSecondQuery : DbCommandInterceptor
    {
        private readonly Func<Task> _action;
        private int _queries;

        public BeforeSecondQuery(Func<Task> action)
        {
            _action = action;
        }

        public bool HasRun { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (++_queries == 2)
            {
                await _action();
                HasRun = true;
            }

            return result;
        }
    }

    private sealed class RecordingPublisher : IRetentionCheckRequestedPublisher
    {
        public List<RetentionCheckRequestedValue> Published { get; } = [];

        public Task PublishAsync(RetentionCheckRequestedValue request, CancellationToken cancellationToken)
        {
            Published.Add(request);
            return Task.CompletedTask;
        }
    }
}
