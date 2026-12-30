using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Controllers;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// The <c>stuck</c> parameter of <c>GET api/schedules/search</c>, and the <c>stuckSince</c> it returns.
///
/// The controller owns the clock and the threshold: it turns them into the cutoff the manager filters on
/// and into each record's stuck date. The filtering itself is covered against SQL Server in
/// ReportScheduledManagerTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportScheduleControllerStuckSearchTests
{
    private static readonly DateTimeOffset Now = new(2027, 4, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PeriodEnd = new(2027, 3, 31, 23, 59, 59, TimeSpan.Zero);
    private static readonly DateTime Created = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Search_Stuck_FiltersOnNowMinusTheThreshold()
    {
        var harness = new Harness("P2D");

        await harness.Controller.Search(stuck: true);

        Assert.Equal(Now - TimeSpan.FromDays(2), harness.StuckBefore);
    }

    [Fact]
    public async Task Search_NotStuck_DoesNotFilter()
    {
        var harness = new Harness("P2D");

        await harness.Controller.Search();

        Assert.True(harness.Searched);
        Assert.Null(harness.StuckBefore);
    }

    [Fact]
    public async Task Search_ThresholdNotConfigured_UsesSevenDays()
    {
        var harness = new Harness(threshold: null);

        await harness.Controller.Search(stuck: true);

        Assert.Equal(Now - TimeSpan.FromDays(7), harness.StuckBefore);
    }

    // The Reports screen can then mark a stuck report without asking for the stuck list.
    [Fact]
    public async Task Search_ReturnsStuckSinceForEachStuckRecord_WhateverTheFilter()
    {
        var harness = new Harness("P7D");
        var stuck = Schedule(ScheduleStatus.EndOfPeriod);
        var finished = Schedule(ScheduleStatus.Submitted);
        var deleted = Schedule(ScheduleStatus.EndOfPeriod, isDeleted: true);
        var recent = Schedule(ScheduleStatus.New, created: Now.UtcDateTime.AddDays(-1));
        harness.Returns(stuck, finished, deleted, recent);

        var page = await harness.SearchAsync(stuck: false);

        Assert.Equal(PeriodEnd + TimeSpan.FromDays(7), page.Records.Single(r => r.Id == stuck.Id).StuckSince);
        Assert.Null(page.Records.Single(r => r.Id == finished.Id).StuckSince);
        Assert.Null(page.Records.Single(r => r.Id == deleted.Id).StuckSince);
        Assert.Null(page.Records.Single(r => r.Id == recent.Id).StuckSince);
    }

    // LEGLINK-1236: the stuck date is worked out from the report status and the ad hoc type. The older
    // schedule status is not read, so a report it calls finished is stuck while its report status is Pending,
    // and a report it calls unfinished is not once its report status says it failed. No report status: not stuck.
    [Fact]
    public async Task Search_StuckSince_FollowsTheReportStatus_WhateverTheOlderStatusSays()
    {
        var harness = new Harness("P7D");
        var pendingThoughSubmitted = Schedule(ScheduleStatus.Submitted);
        pendingThoughSubmitted.ReportStatus = LifecycleReportStatus.Pending;
        var failed = Schedule(ScheduleStatus.EndOfPeriod);
        failed.ReportStatus = LifecycleReportStatus.Failure;
        var noStatus = Schedule(ScheduleStatus.EndOfPeriod);
        noStatus.ReportStatus = null;
        harness.Returns(pendingThoughSubmitted, failed, noStatus);

        var page = await harness.SearchAsync(stuck: false);

        Assert.Equal(PeriodEnd + TimeSpan.FromDays(7), page.Records.Single(r => r.Id == pendingThoughSubmitted.Id).StuckSince);
        Assert.Null(page.Records.Single(r => r.Id == failed.Id).StuckSince);
        Assert.Null(page.Records.Single(r => r.Id == noStatus.Id).StuckSince);
    }

    // LEGLINK-2045: an ad hoc report does not wait for its reporting period to end, so its stuck date counts
    // from its creation. A scheduled report with the same dates is still waiting for its period.
    [Fact]
    public async Task Search_PeriodStillOpen_ReturnsStuckSinceForTheAdHocReportOnly()
    {
        var harness = new Harness("P7D");
        var created = Now.UtcDateTime.AddDays(-10);
        var openPeriodEnd = Now.AddDays(20);
        var adHoc = Schedule(ScheduleStatus.New, created: created, periodEnd: openPeriodEnd);
        var scheduled = Schedule(ScheduleStatus.Scheduled, created: created, periodEnd: openPeriodEnd);
        harness.Returns(adHoc, scheduled);

        var page = await harness.SearchAsync(stuck: false);

        Assert.Equal(Now.AddDays(-3), page.Records.Single(r => r.Id == adHoc.Id).StuckSince);
        Assert.Null(page.Records.Single(r => r.Id == scheduled.Id).StuckSince);
    }

    // LEGLINK-1236: the list is filtered by the report's lifecycle status, which reaches the manager as given.
    [Fact]
    public async Task Search_ReportStatus_ReachesTheManager()
    {
        var harness = new Harness("P7D");

        await harness.Controller.Search(reportStatus: [LifecycleReportStatus.Failure, LifecycleReportStatus.Pending]);

        Assert.Equal([LifecycleReportStatus.Failure, LifecycleReportStatus.Pending], harness.ReportStatuses);
    }

    [Fact]
    public async Task Search_NoReportStatus_LeavesTheFilterOut()
    {
        var harness = new Harness("P7D");

        await harness.Controller.Search();

        Assert.True(harness.Searched);
        Assert.Null(harness.ReportStatuses);
    }

    private static ReportScheduleModel Schedule(ScheduleStatus status,
                                                bool isDeleted = false,
                                                DateTime? created = null,
                                                DateTimeOffset? periodEnd = null)
    {
        var reportEndDate = periodEnd ?? PeriodEnd;

        return new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = "facility-a",
            Status = status,
            // What a report in that state has in the fields the stuck rule reads: only an ad hoc report is
            // created New, and a report is Pending until it finishes.
            AdHocType = status == ScheduleStatus.New ? AdHocType.Manual : null,
            ReportStatus = status switch
            {
                ScheduleStatus.Submitted => LifecycleReportStatus.Completed,
                ScheduleStatus.CompletedNotSubmitted => LifecycleReportStatus.CompletedNotSubmitted,
                _ => LifecycleReportStatus.Pending
            },
            IsDeleted = isDeleted,
            CreateDate = created ?? Created,
            ReportStartDate = reportEndDate.AddMonths(-1),
            ReportEndDate = reportEndDate
        };
    }

    private sealed class Harness
    {
        private readonly Mock<IReportScheduledManager> _manager = new();
        private List<ReportScheduleModel> _records = [];

        public Harness(string? threshold)
        {
            var values = new Dictionary<string, string?>();
            if (threshold is not null)
            {
                values[StuckReportSettings.ThresholdKey] = threshold;
            }

            _manager
                .Setup(m => m.SearchAsync(
                    It.IsAny<string?>(), It.IsAny<Frequency?>(), It.IsAny<string?>(),
                    It.IsAny<DateTime?>(), It.IsAny<DateTime?>(),
                    It.IsAny<ScheduleStatus[]?>(), It.IsAny<bool?>(),
                    It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<SortOrder?>(),
                    It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>(),
                    It.IsAny<DateOnly?>(), It.IsAny<Guid?>(), It.IsAny<DateTimeOffset?>(),
                    It.IsAny<LifecycleReportStatus[]?>()))
                // Read by position: the search takes more arguments than a typed Moq callback can.
                .Returns(new InvocationFunc(invocation =>
                {
                    var pageSize = (int)invocation.Arguments[10];
                    var pageNumber = (int)invocation.Arguments[11];
                    Searched = true;
                    StuckBefore = (DateTimeOffset?)invocation.Arguments[15];
                    ReportStatuses = (LifecycleReportStatus[]?)invocation.Arguments[16];
                    return Task.FromResult(new PagedConfigModel<ReportScheduleModel>(
                        _records, new PaginationMetadata(pageSize, pageNumber, _records.Count)));
                }));

            Controller = new ReportScheduleController(
                Mock.Of<ILogger<ReportScheduleController>>(),
                Mock.Of<IDatabase>(),
                _manager.Object,
                ManifestProducerMocks.Create().Object,
                StuckReportSettings.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(values).Build()),
                new FakeTimeProvider(Now))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
        }

        public ReportScheduleController Controller { get; }

        public bool Searched { get; private set; }

        public DateTimeOffset? StuckBefore { get; private set; }

        public LifecycleReportStatus[]? ReportStatuses { get; private set; }

        public void Returns(params ReportScheduleModel[] records) => _records = [.. records];

        public async Task<PagedConfigModel<ReportScheduleApiModel>> SearchAsync(bool stuck)
        {
            var result = await Controller.Search(stuck: stuck);
            var ok = Assert.IsType<OkObjectResult>(result.Result);

            return Assert.IsType<PagedConfigModel<ReportScheduleApiModel>>(ok.Value);
        }
    }
}
