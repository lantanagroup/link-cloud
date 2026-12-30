using System.Reflection;
using FluentAssertions;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using Link.UI.Models;
using Link.UI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Link.UI.Tests;

/// <summary>
/// A soft-deleted report can be restored when it had finished (Completed, Completed Not Submitted, Failure)
/// or was still waiting for its reporting period to end. One deleted while in progress was aborted and
/// cannot be, and neither can one with no report status. The rule is read from the report status and
/// EndOfReportPeriodJobHasRun, never from the older schedule status. The UI disables Restore with a reason
/// and the service refuses too.
/// </summary>
public class ReportRestoreRuleTests
{
    private const string FacilityId = "facility-1";
    private static readonly Guid ReportId = Guid.Parse("0f4bb0b5-3c1b-4f62-9f38-2d6d1b1b7a11");

    private const string Aborted = ReportStatusRules.RestoreBlockedDetail;
    private const string NoStatus = ReportStatusRules.RestoreNoStatusDetail;

    // status, EndOfReportPeriodJobHasRun, why restore is refused (null when it is allowed)
    public static TheoryData<ReportStatus?, bool, string?> Cases => new()
    {
        { ReportStatus.Pending, false, null },          // cleaned up while waiting for its period to end
        { ReportStatus.Pending, true, Aborted },        // aborted before Canceled was stored
        { ReportStatus.Canceled, true, Aborted },       // aborted
        { ReportStatus.Completed, true, null },
        { ReportStatus.CompletedNotSubmitted, true, null },
        { ReportStatus.Failure, true, null },
        { null, false, NoStatus },
        { null, true, NoStatus }
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Deleted_report_restores_unless_it_was_aborted_or_has_no_status(ReportStatus? status, bool jobHasRun, string? blocked)
    {
        FacilityViewRules.CanRestore(status, jobHasRun, deleted: true).Should().Be(blocked is null);
        FacilityViewRules.CanRestore(status, jobHasRun, deleted: true).Should().Be(ReportStatusRules.CanRestore(status, jobHasRun, isDeleted: true));
        FacilityViewRules.CanRestore(status, jobHasRun, deleted: false).Should().BeFalse();
        FacilityViewRules.RestoreBlockedReason(status, jobHasRun).Should().Be(blocked);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Deleted_rows_carry_the_restore_rule_and_its_reason(ReportStatus? status, bool jobHasRun, string? blocked)
    {
        var row = FacilityViewService.ToReportRow(Schedule(status, jobHasRun, deleted: true), census: null, population: null);

        row.Deleted.Should().BeTrue();
        row.CanRestore.Should().Be(blocked is null);
        row.RestoreBlockedReason.Should().Be(blocked);
    }

    [Fact]
    public void A_row_that_is_not_deleted_carries_no_restore_reason()
    {
        var row = FacilityViewService.ToReportRow(Schedule(ReportStatus.Pending, jobHasRun: true, deleted: false), census: null, population: null);

        row.CanRestore.Should().BeFalse();
        row.RestoreBlockedReason.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Restore_calls_admin_only_for_a_restorable_report(ReportStatus? status, bool jobHasRun, string? blocked)
    {
        var restored = 0;
        var service = View(status, jobHasRun, () => restored++);

        var result = await service.RestoreReportAsync(FacilityId, ReportId.ToString(), CancellationToken.None);

        result.Succeeded.Should().Be(blocked is null);
        restored.Should().Be(blocked is null ? 1 : 0);
        if (blocked is not null)
            result.Message.Should().Be(blocked);
    }

    // The older schedule status says the opposite of the report status in each case, and is not read.
    [Theory]
    [InlineData(LantanaGroup.Link.Shared.Application.Enums.ScheduleStatus.Submitted, ReportStatus.Canceled, false)]
    [InlineData(LantanaGroup.Link.Shared.Application.Enums.ScheduleStatus.EndOfPeriod, ReportStatus.Completed, true)]
    [InlineData(LantanaGroup.Link.Shared.Application.Enums.ScheduleStatus.CompletedNotSubmitted, ReportStatus.CompletedNotSubmitted, true)]
    public void The_older_schedule_status_does_not_decide_restore(
        LantanaGroup.Link.Shared.Application.Enums.ScheduleStatus older, ReportStatus status, bool expected)
    {
        var schedule = Schedule(status, jobHasRun: true, deleted: true);
        schedule.Status = older;

        FacilityViewService.ToReportRow(schedule, census: null, population: null).CanRestore.Should().Be(expected);
    }

    [Fact]
    public void Delete_and_abort_confirmations_say_whether_restore_will_work()
    {
        // A report that can be cleaned up can always be restored; an aborted one never can.
        FacilityViewRules.CleanUpRestoreNote.Should().Contain("can be restored later");
        FacilityViewRules.AbortRestoreNote.Should().Contain("Reports deleted mid flight cannot be restored.");

        foreach (var relative in new[]
        {
            "DotNet/Link.UI/Views/Reports/Index.cshtml",
            "DotNet/Link.UI/Views/Tenants/_ViewReports.cshtml"
        })
        {
            var text = File.ReadAllText(RepoFile(relative));
            text.Should().Contain("new[] { FacilityViewRules.AbortRestoreNote }, \"\", \"Hold to stop\")");
            text.Should().Contain("new[] { FacilityViewRules.CleanUpRestoreNote, \"Acquisition logs for this report are removed with it.\" }");
        }
    }

    [Fact]
    public void Blocked_restore_is_disabled_with_a_focusable_reason()
    {
        foreach (var relative in new[]
        {
            "DotNet/Link.UI/Views/Reports/Index.cshtml",
            "DotNet/Link.UI/Views/Tenants/_ViewReports.cshtml"
        })
        {
            var text = File.ReadAllText(RepoFile(relative));
            text.Should().Contain("@if (report.Deleted && report.CanRestore)");
            text.Should().Contain("else if (report.Deleted)");
            text.Should().Contain("<span class=\"d-inline-block\" tabindex=\"0\" data-bs-toggle=\"tooltip\" title=\"@report.RestoreBlockedReason\"");
            text.Should().Contain("data-restore-blocked><button type=\"button\" class=\"btn btn-sm btn-success lu-icon-btn\" disabled");
            text.Should().NotContain("The report is soft-deleted and can be restored later.");
        }

        // The rule lives in Shared only, and this page does not read the older schedule status.
        var rules = File.ReadAllText(RepoFile("DotNet/Link.UI/Services/FacilityViewRules.cs"));
        rules.Should().Contain("ReportStatusRules.CanRestore(status, endOfReportPeriodJobHasRun, deleted)");
        rules.Should().NotContain("ScheduleStatus");
    }

    private static ReportScheduleApiModel Schedule(ReportStatus? status, bool jobHasRun, bool deleted) => new()
    {
        Id = ReportId,
        FacilityId = FacilityId,
        ReportStatus = status,
        EndOfReportPeriodJobHasRun = jobHasRun,
        IsDeleted = deleted
    };

    private static FacilityViewService View(ReportStatus? status, bool jobHasRun, Action restored)
    {
        var reports = Stub.Create<IReportServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["GetScheduleAsync"] = _ => Task.FromResult(new LinkApiResponse<ReportScheduleApiModel>
            {
                StatusCode = StatusCodes.Status200OK,
                Body = Schedule(status, jobHasRun, deleted: true)
            })
        });
        var admin = Stub.Create<IAdminBffIntegrationClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["RestoreAggregateReportAsync"] = _ =>
            {
                restored();
                return Task.FromResult(new LinkApiResponse { StatusCode = StatusCodes.Status204NoContent });
            }
        });
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal));
        return new FacilityViewService(
            facilities,
            reports,
            acquisition: null,
            normalization: null,
            dmrp: null,
            admin: admin,
            Options.Create(new LinkUiFeatureOptions()),
            NullLogger<FacilityViewService>.Instance);
    }

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DotNet", "Link.UI", "Link.UI.csproj")))
            dir = dir.Parent;
        dir.Should().NotBeNull();
        return Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private class Stub : DispatchProxy
    {
        public Dictionary<string, Func<object?[]?, object?>> Methods { get; set; } = new(StringComparer.Ordinal);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is not null && Methods.TryGetValue(targetMethod.Name, out var method))
                return method(args);
            throw new NotSupportedException(targetMethod?.Name);
        }

        public static T Create<T>(Dictionary<string, Func<object?[]?, object?>> methods) where T : class
        {
            var created = DispatchProxy.Create<T, Stub>();
            ((Stub)(object)created).Methods = methods;
            return created;
        }
    }
}
