using FluentAssertions;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Integration.DMRP;
using LantanaGroup.Link.Shared.Application.Models.Integration.Normalization;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using Link.UI.Models;
using Link.UI.Services;
using Xunit;

namespace Link.UI.Tests;

public class FacilityViewRulesTests
{
    [Theory]
    [InlineData(null, "reports")]
    [InlineData("  ", "reports")]
    [InlineData("HSLOC", "hsloc")]
    [InlineData("dashboard", "reports")]
    public void Unknown_section_falls_back_to_reports(string? section, string expected)
    {
        FacilityViewRules.NormalizeSection(section).Should().Be(expected);
    }

    [Fact]
    public void Page_size_outside_the_allowed_set_uses_the_default()
    {
        FacilityViewRules.ClampPage(0).Should().Be(1);
        FacilityViewRules.ClampPageSize(7).Should().Be(FacilityViewRules.DefaultPageSize);
        FacilityViewRules.ClampPageSize(20).Should().Be(20);
    }

    [Fact]
    public void Period_end_includes_the_chosen_calendar_day()
    {
        var day = new DateOnly(2026, 3, 15);
        FacilityViewRules.PeriodStart(day).Should().Be(new DateTime(2026, 3, 15, 0, 0, 0));
        FacilityViewRules.PeriodEnd(day).Should().Be(new DateTime(2026, 3, 15, 23, 59, 59));
        FacilityViewRules.PeriodEnd(null).Should().BeNull();
    }

    [Fact]
    public void When_shows_labeled_utc_for_both_clocks()
    {
        var instant = new DateTime(2026, 10, 7, 12, 49, 40, DateTimeKind.Utc);

        FacilityViewRules.When(instant).Should().Be("2026-10-07 12:49:40 UTC");
        FacilityViewRules.When((DateTime?)instant).Should().Be(LinkUiTime.Display(instant));
        FacilityViewRules.When(default(DateTime)).Should().BeEmpty();
        FacilityViewRules.When((DateTime?)null).Should().BeEmpty();
    }

    [Fact]
    public void Blank_report_id_is_no_filter_and_a_non_guid_is_an_error()
    {
        FacilityViewRules.ParseReportId("  ", out var blank).Should().BeNull();
        blank.Should().BeNull();

        FacilityViewRules.ParseReportId("not-a-guid", out var error).Should().BeNull();
        error.Should().Be("Report ID is not a valid id.");

        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        FacilityViewRules.ParseReportId(id.ToString(), out var none).Should().Be(id);
        none.Should().BeNull();
    }

    [Fact]
    public void Status_filter_accepts_a_comma_list_and_ignores_unknown_names()
    {
        var parsed = FacilityViewRules.ParseStatuses(["Pending, Failure", "nope", "pending", "CompletedNotSubmitted"]);
        parsed.Should().Equal(ReportStatus.Pending, ReportStatus.Failure, ReportStatus.CompletedNotSubmitted);
    }

    // An older link names schedule statuses. They are not report statuses, so they filter by nothing;
    // neither does a number, which Enum.TryParse would otherwise take.
    [Fact]
    public void Status_filter_drops_the_older_schedule_statuses_and_numbers()
    {
        FacilityViewRules.ParseStatuses(["New,Scheduled,EndOfPeriod", "Submitted", "1", "99"]).Should().BeEmpty();
    }

    [Fact]
    public void Status_filter_offers_every_report_status()
    {
        FacilityViewRules.StatusOptions.Should().Equal(
            ReportStatus.Pending,
            ReportStatus.Completed,
            ReportStatus.CompletedNotSubmitted,
            ReportStatus.Failure,
            ReportStatus.Canceled);
    }

    // The same wording as the Admin UI.
    [Theory]
    [InlineData(ReportStatus.Pending, "Pending")]
    [InlineData(ReportStatus.Completed, "Completed")]
    [InlineData(ReportStatus.CompletedNotSubmitted, "Completed (Submission Skipped)")]
    [InlineData(ReportStatus.Failure, "Failure")]
    [InlineData(ReportStatus.Canceled, "Canceled")]
    [InlineData(null, "Not recorded")]
    public void Status_labels_come_from_the_report_status(ReportStatus? status, string label)
    {
        FacilityViewRules.StatusLabel(status).Should().Be(label);
    }

    // Pending covers two reports: one in progress (EndOfReportPeriodJobHasRun) and one still waiting for its
    // reporting period to end.
    [Theory]
    [InlineData(ReportStatus.Pending, true, "au-badge-active")]
    [InlineData(ReportStatus.Pending, false, "au-badge-muted")]
    [InlineData(ReportStatus.Completed, true, "au-badge-success")]
    [InlineData(ReportStatus.CompletedNotSubmitted, true, "au-badge-muted")]
    [InlineData(ReportStatus.Failure, true, "au-badge-danger")]
    [InlineData(ReportStatus.Canceled, true, "au-badge-warning")]
    [InlineData(null, false, "au-badge-muted")]
    [InlineData(null, true, "au-badge-muted")]
    public void Status_pills_come_from_the_report_status(ReportStatus? status, bool jobHasRun, string pill)
    {
        FacilityViewRules.StatusBadge(status, jobHasRun).Should().Be(pill);
        StatusPills.ForReport(status, jobHasRun).Should().Be(pill);
    }

    // status, EndOfReportPeriodJobHasRun, deleted -> rerun, abort, clean up, restore
    [Theory]
    [InlineData(ReportStatus.Pending, false, false, false, false, true, false)]   // waiting for its period to end
    [InlineData(ReportStatus.Pending, true, false, false, true, false, false)]    // in progress
    [InlineData(ReportStatus.Completed, true, false, true, false, true, false)]
    [InlineData(ReportStatus.CompletedNotSubmitted, true, false, true, false, true, false)]
    [InlineData(ReportStatus.Failure, true, false, true, false, true, false)]
    [InlineData(null, false, false, false, false, false, false)]                  // no report status
    [InlineData(null, true, false, false, false, false, false)]
    [InlineData(ReportStatus.Pending, false, true, false, false, false, true)]    // cleaned up while waiting
    [InlineData(ReportStatus.Pending, true, true, false, false, false, false)]    // aborted before Canceled was stored
    [InlineData(ReportStatus.Canceled, true, true, false, false, false, false)]   // aborted
    [InlineData(ReportStatus.Completed, true, true, false, false, false, true)]
    [InlineData(ReportStatus.CompletedNotSubmitted, true, true, false, false, false, true)]
    [InlineData(ReportStatus.Failure, true, true, false, false, false, true)]
    [InlineData(null, true, true, false, false, false, false)]
    public void Report_actions_follow_the_report_status(
        ReportStatus? status, bool jobHasRun, bool deleted, bool rerun, bool abort, bool cleanUp, bool restore)
    {
        FacilityViewRules.CanResubmit(status, deleted).Should().Be(rerun);
        FacilityViewRules.CanAbort(status, jobHasRun, deleted).Should().Be(abort);
        FacilityViewRules.CanCleanUp(status, jobHasRun, deleted).Should().Be(cleanUp);
        FacilityViewRules.CanRestore(status, jobHasRun, deleted).Should().Be(restore);

        // A test facility's reports change only inside a scenario run.
        FacilityViewRules.CanResubmit(status, deleted, isTest: true).Should().BeFalse();

        // The row carries the same answers, whatever the older schedule status says.
        foreach (var older in Enum.GetValues<ScheduleStatus>())
        {
            var row = FacilityViewService.ToReportRow(new ReportScheduleApiModel
            {
                Status = older,
                ReportStatus = status,
                EndOfReportPeriodJobHasRun = jobHasRun,
                IsDeleted = deleted
            }, census: null, population: null);

            row.Status.Should().Be(status);
            row.StatusLabel.Should().Be(FacilityViewRules.StatusLabel(status));
            row.CanResubmit.Should().Be(rerun);
            row.CanAbort.Should().Be(abort);
            row.CanCleanUp.Should().Be(cleanUp);
            row.CanRestore.Should().Be(restore);
        }
    }

    [Fact]
    public void Enrolled_reporting_treats_null_arrays_as_empty()
    {
        var enrolled = FacilityViewRules.Enrolled(new TenantScheduledReportConfig
        {
            Daily = ["NHSN"],
            Weekly = null!,
            Monthly = null!
        });

        enrolled.Select(item => item.Cadence).Should().Equal("Daily", "Weekly", "Monthly");
        enrolled[0].Measures.Should().Equal("NHSN");
        enrolled[1].Measures.Should().BeEmpty();
        enrolled[2].Measures.Should().BeEmpty();
        FacilityViewRules.Enrolled(null)[0].Measures.Should().BeEmpty();
    }

    [Fact]
    public void Location_tree_nests_children_and_marks_mapped_locations()
    {
        var hsloc = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var roots = FacilityViewRules.BuildLocationTree(
        [
            Location("icu", "ward", "ICU", hsloc),
            Location("ward", null, "Ward", null),
            Location("icu", "other", "Duplicate", hsloc)
        ]);

        roots.Should().ContainSingle();
        roots[0].LocationId.Should().Be("ward");
        roots[0].Mapped.Should().BeFalse();
        roots[0].Children.Should().ContainSingle();
        roots[0].Children[0].LocationId.Should().Be("icu");
        roots[0].Children[0].Mapped.Should().BeTrue();
        roots[0].Children[0].Mappings.Should().ContainSingle().Which.Hsloc.Should().NotBe("Unmapped");
    }

    [Fact]
    public void Location_tree_breaks_a_cycle_and_keeps_an_unknown_parent_as_a_root()
    {
        var roots = FacilityViewRules.BuildLocationTree(
        [
            Location("a", "b", "A", null),
            Location("b", "a", "B", null),
            Location("orphan", "missing", "Orphan", null)
        ]);

        roots.Select(node => node.LocationId).Should().BeEquivalentTo("a", "orphan");
        var a = roots.Single(node => node.LocationId == "a");
        a.Children.Should().ContainSingle().Which.LocationId.Should().Be("b");
        a.Children[0].Children.Should().BeEmpty();
        FacilityViewRules.FindLocation(roots, "b")!.Name.Should().Be("B");
        FacilityViewRules.FindLocation(roots, "missing").Should().BeNull();
    }

    [Fact]
    public void Plans_default_to_the_newest_period_and_honor_the_filters()
    {
        var plans = new[]
        {
            Plan("CAUTI", "dqm-a", Frequency.Monthly, 2025, 1, reporting: true),
            Plan("CLABSI", "dqm-b", Frequency.Weekly, 2026, 3, reporting: false),
            Plan("CAUTI", "dqm-a", Frequency.Monthly, 2026, 3, reporting: true)
        };

        var visible = FacilityViewRules.VisiblePlans(plans, new FacilityViewQuery(), out var paging);
        visible.Select(row => row.Measure + " " + row.Period).Should().Equal(
            "CAUTI March 2026",
            "CLABSI March 2026",
            "CAUTI January 2025");
        paging.TotalCount.Should().Be(3);

        var filtered = FacilityViewRules.VisiblePlans(plans, new FacilityViewQuery
        {
            Measure = "cauti",
            Period = "2026-3",
            Reporting = "true",
            Cadence = "monthly",
            PageSize = 5,
            Page = 9
        }, out var filteredPaging);

        filtered.Should().ContainSingle().Which.Measure.Should().Be("CAUTI");
        filteredPaging.Page.Should().Be(1);
        filteredPaging.PageSize.Should().Be(5);

        FacilityViewRules.PeriodOptions(plans).Select(option => option.Key).Should().Equal("2026-3", "2025-1");
        FacilityViewRules.CadenceOptions(plans).Should().Equal("Weekly", "Monthly");
    }

    private static FacilityLocationTreeApiModel Location(string id, string? partOf, string name, Guid? hsloc) =>
        new()
        {
            Id = id,
            LocationId = id,
            PartOfId = partOf,
            LocationName = name,
            Mappings =
            [
                new FacilityLocationTreeMappingApiModel
                {
                    Id = id + "-map",
                    LocalCodeSystem = "local",
                    LocalCode = id,
                    HSLOCId = hsloc,
                    HSLOCCode = hsloc is null ? null : "1025-2"
                }
            ]
        };

    private static FacilityReportingPlanModel Plan(
        string measure,
        string dqm,
        Frequency frequency,
        int year,
        int month,
        bool reporting) =>
        new()
        {
            Measure = measure,
            DQM = dqm,
            Frequency = frequency,
            ReportingYear = year,
            ReportingMonth = month,
            IsReporting = reporting
        };
}
