using System.Reflection;
using FluentAssertions;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Integration.Tenant;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using Link.UI.Controllers;
using Link.UI.Models;
using Link.UI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Link.UI.Tests;

/// <summary>
/// LEGLINK-2108. Soft-deleting a facility deletes its reports with it, but a report restored on its own is
/// no longer deleted while its facility still is. Tenant refuses a rerun for it, so Link UI does not offer one.
/// </summary>
public class DeletedFacilityRerunTests
{
    private const string DeletedFacility = "facility-deleted";
    private const string LiveFacility = "facility-live";
    private static readonly Guid ReportId = Guid.Parse("6b79dec7-7de6-49c0-b0b4-c933e8ca2139");

    [Fact]
    public void A_soft_deleted_facility_is_deleted_in_the_index_and_not_missing()
    {
        var index = FacilityTestIndex.FromFlags(
        [
            new FacilityFlag { FacilityId = DeletedFacility, IsDeleted = true, NhsnOrgId = "17150", FacilityName = "Closed Hospital" },
            new FacilityFlag { FacilityId = LiveFacility }
        ]);

        index.IsDeleted(DeletedFacility).Should().BeTrue();
        index.IsDeleted(" FACILITY-DELETED ").Should().BeTrue();
        index.IsDeleted(LiveFacility).Should().BeFalse();
        index.IsMissing(DeletedFacility).Should().BeFalse();
        // Still labelled: the report rows of a deleted facility are listed like any other.
        index.Label(DeletedFacility).Should().Be(FacilityLabelRules.Text(DeletedFacility, "17150", "Closed Hospital"));
    }

    [Fact]
    public void A_facility_tenant_did_not_list_or_could_not_be_asked_about_is_not_deleted()
    {
        var index = FacilityTestIndex.FromFlags([new FacilityFlag { FacilityId = LiveFacility }]);

        index.IsDeleted("removed").Should().BeFalse();
        index.IsDeleted(null).Should().BeFalse();
        FacilityTestIndex.Unreachable.IsDeleted(DeletedFacility).Should().BeFalse();
        FacilityTestIndex.None.IsDeleted(DeletedFacility).Should().BeFalse();
        FacilityTestIndex.FromIds([DeletedFacility], truncated: false).IsDeleted(DeletedFacility).Should().BeFalse();
    }

    [Fact]
    public async Task The_reports_list_offers_no_rerun_under_a_deleted_facility_until_it_is_restored()
    {
        var facilityDeleted = true;
        var controller = ReportsList(() =>
        [
            new FacilityFlag { FacilityId = DeletedFacility, IsDeleted = facilityDeleted },
            new FacilityFlag { FacilityId = LiveFacility }
        ]);

        var page = await IndexAsync(controller);

        // Neither report is deleted: the one under the deleted facility was restored on its own.
        page.Reports.Should().OnlyContain(report => !report.Deleted && report.Status == ReportStatus.Completed);
        page.Reports.Single(report => report.FacilityId == DeletedFacility).CanResubmit.Should().BeFalse();
        page.Reports.Single(report => report.FacilityId == LiveFacility).CanResubmit.Should().BeTrue();

        facilityDeleted = false;
        page = await IndexAsync(controller);

        page.Reports.Should().OnlyContain(report => report.CanResubmit);
    }

    [Fact]
    public async Task A_rerun_under_a_deleted_facility_is_refused_with_the_reason_before_tenant_is_asked()
    {
        var regenerated = 0;
        var flagReads = 0;
        var service = View(
            StatusCodes.Status404NotFound,
            () => regenerated++,
            () =>
            {
                flagReads++;
                return Flags(new FacilityFlag { FacilityId = DeletedFacility, IsDeleted = true });
            });

        var result = await service.ResubmitAsync(DeletedFacility, ReportId.ToString(), bypassSubmission: false, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Message.Should().Be("This report cannot be rerun: its facility has been deleted.");
        result.Message.Should().Be(FacilityViewRules.FacilityDeletedRerunBlocked);
        regenerated.Should().Be(0);
        flagReads.Should().Be(1);
    }

    [Fact]
    public async Task A_rerun_under_a_live_facility_goes_to_tenant_without_a_flag_read()
    {
        var regenerated = 0;
        var flagReads = 0;
        var service = View(
            StatusCodes.Status200OK,
            () => regenerated++,
            () =>
            {
                flagReads++;
                return Flags();
            });

        var result = await service.ResubmitAsync(DeletedFacility, ReportId.ToString(), bypassSubmission: false, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        regenerated.Should().Be(1);
        flagReads.Should().Be(0);
    }

    // Unchanged by LEGLINK-2108: these still go on to Tenant, which answers for them.
    [Theory]
    [InlineData("never-had")]
    [InlineData("flags-unreachable")]
    [InlineData("flags-throw")]
    [InlineData("listed-as-live")]
    public async Task A_rerun_under_a_facility_not_known_to_be_deleted_is_left_to_tenant(string flagAnswer)
    {
        var regenerated = 0;
        var service = View(
            StatusCodes.Status404NotFound,
            () => regenerated++,
            () => flagAnswer switch
            {
                "never-had" => Flags(),
                "flags-unreachable" => Task.FromResult(new LinkApiResponse<List<FacilityFlag>> { StatusCode = StatusCodes.Status500InternalServerError }),
                "flags-throw" => throw new HttpRequestException("Tenant is down."),
                _ => Flags(new FacilityFlag { FacilityId = DeletedFacility })
            });

        var result = await service.ResubmitAsync(DeletedFacility, ReportId.ToString(), bypassSubmission: false, CancellationToken.None);

        result.Message.Should().NotBe(FacilityViewRules.FacilityDeletedRerunBlocked);
        regenerated.Should().Be(1);
    }

    // Tenant answers a soft-deleted facility by id with a 404, so its facility view has no report rows to offer a rerun on.
    [Fact]
    public async Task The_facility_view_of_a_deleted_facility_is_not_found_and_lists_no_reports()
    {
        var searches = 0;
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["GetAsync"] = _ => Task.FromResult(new LinkApiResponse<FacilityModel> { StatusCode = StatusCodes.Status404NotFound })
        });
        var reports = Stub.Create<IReportServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitySchedulesAsync"] = _ =>
            {
                searches++;
                return Task.FromResult(Schedules(DeletedFacility));
            }
        });
        var service = ViewService(facilities, reports);

        var page = await service.LoadAsync(DeletedFacility, new FacilityViewQuery(), CancellationToken.None);

        page.NotFound.Should().BeTrue();
        page.Reports.Should().BeEmpty();
        searches.Should().Be(0);
    }

    private static async Task<ReportsListModel> IndexAsync(ReportsController controller)
    {
        var result = await controller.Index(new ReportsListQuery(), CancellationToken.None);
        return Assert.IsType<ReportsListModel>(Assert.IsType<ViewResult>(result).Model);
    }

    private static ReportsController ReportsList(Func<FacilityFlag[]> flags)
    {
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["GetFacilityFlagsAsync"] = _ => Flags(flags())
        });
        var reports = Stub.Create<IReportServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitySchedulesAsync"] = _ => Task.FromResult(Schedules(DeletedFacility, LiveFacility))
        });
        var features = Options.Create(new LinkUiFeatureOptions());
        var service = new ReportsService(
            facilities,
            reports,
            null,
            null,
            null,
            features,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<ReportsService>.Instance);
        return new ReportsController(
            service,
            null!,
            new FacilityTestLookup(facilities, NullLogger<FacilityTestLookup>.Instance),
            features,
            null!);
    }

    /// <summary>A facility view service whose facility read answers <paramref name="facilityStatus"/>.</summary>
    private static FacilityViewService View(
        int facilityStatus,
        Action regenerated,
        Func<Task<LinkApiResponse<List<FacilityFlag>>>> flags)
    {
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["GetAsync"] = _ => Task.FromResult(new LinkApiResponse<FacilityModel>
            {
                StatusCode = facilityStatus,
                Body = facilityStatus == StatusCodes.Status200OK ? new FacilityModel { FacilityId = DeletedFacility } : null
            }),
            ["GetFacilityFlagsAsync"] = _ => flags(),
            // Tenant's own answer for a facility it will not return by id.
            ["RegenerateReportAsync"] = _ =>
            {
                regenerated();
                return Task.FromResult(new LinkApiResponse<GenerateAdhocReportResponseApiModel>
                {
                    StatusCode = facilityStatus == StatusCodes.Status200OK ? StatusCodes.Status200OK : StatusCodes.Status404NotFound,
                    Body = facilityStatus == StatusCodes.Status200OK
                        ? new GenerateAdhocReportResponseApiModel { ReportId = Guid.NewGuid() }
                        : null
                });
            }
        });
        var reports = Stub.Create<IReportServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["GetScheduleAsync"] = _ => Task.FromResult(new LinkApiResponse<ReportScheduleApiModel>
            {
                StatusCode = StatusCodes.Status200OK,
                Body = Schedule(DeletedFacility)
            })
        });
        return ViewService(facilities, reports);
    }

    private static FacilityViewService ViewService(IFacilityServiceClient facilities, IReportServiceClient reports) =>
        new(
            facilities,
            reports,
            acquisition: null,
            normalization: null,
            dmrp: null,
            admin: null,
            Options.Create(new LinkUiFeatureOptions()),
            NullLogger<FacilityViewService>.Instance);

    private static Task<LinkApiResponse<List<FacilityFlag>>> Flags(params FacilityFlag[] flags) =>
        Task.FromResult(new LinkApiResponse<List<FacilityFlag>> { StatusCode = StatusCodes.Status200OK, Body = flags.ToList() });

    // Completed and not deleted, so only the facility can close the rerun.
    private static ReportScheduleApiModel Schedule(string facilityId) => new()
    {
        Id = ReportId,
        FacilityId = facilityId,
        ReportStatus = ReportStatus.Completed,
        IsDeleted = false
    };

    private static LinkApiResponse<PagedConfigModel<ReportScheduleApiModel>> Schedules(params string[] facilityIds) => new()
    {
        StatusCode = StatusCodes.Status200OK,
        Body = new PagedConfigModel<ReportScheduleApiModel>(
            facilityIds.Select(Schedule).ToList(),
            new PaginationMetadata(10, 1, facilityIds.Length))
    };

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
