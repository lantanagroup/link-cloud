using System.Reflection;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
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

public class FacilityLabelTests
{
    [Theory]
    [InlineData("fac-1", null, "General", "fac-1")]
    [InlineData("fac-1", "   ", "General", "fac-1")]
    [InlineData("fac-1", "17150", null, "17150")]
    [InlineData("fac-1", "17150", "  ", "17150")]
    [InlineData("fac-1", "17150", "General", "17150 / General")]
    public void The_label_uses_the_org_id_when_it_is_set(string facilityId, string? orgId, string? name, string expected)
    {
        Assert.Equal(expected, FacilityLabelRules.Text(facilityId, orgId, name));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("1715", false)]
    [InlineData("171501", false)]
    [InlineData("1715a", false)]
    [InlineData(" 17150 ", true)]
    public void Only_five_digits_look_like_an_org_id(string? value, bool expected)
    {
        Assert.Equal(expected, FacilityLabelRules.LooksLikeOrgId(value));
    }

    [Fact]
    public void Flags_carry_the_org_id_and_name_and_an_unknown_id_falls_back()
    {
        var index = FacilityTestIndex.FromFlags(
        [
            new FacilityFlag { FacilityId = "fac-1", IsTest = false, NhsnOrgId = "17150", FacilityName = "General" },
            new FacilityFlag { FacilityId = "fac-2", IsTest = true, NhsnOrgId = "22222", FacilityName = null },
            new FacilityFlag { FacilityId = "fac-3", IsTest = false }
        ]);

        Assert.Equal("17150 / General", index.Label("FAC-1"));
        Assert.Equal("22222", index.Label("fac-2"));
        Assert.Equal("fac-3", index.Label("fac-3"));
        Assert.Equal("missing", index.Label("missing"));
        Assert.Equal("missing", FacilityTestIndex.Unreachable.Label("missing"));
        Assert.False(index.IsTest("fac-1"));
        Assert.True(index.IsTest("fac-2"));
    }

    [Fact]
    public async Task A_single_org_match_becomes_the_facility_id()
    {
        var resolution = await Resolve(
        [
            new FacilityModel { FacilityId = "fac-1", NhsnOrgId = "17150", FacilityName = "General" }
        ]);

        Assert.True(resolution.Matched);
        Assert.Equal("fac-1", resolution.FacilityId);
    }

    [Fact]
    public async Task An_exact_org_id_wins_when_several_rows_match()
    {
        var resolution = await Resolve(
        [
            new FacilityModel { FacilityId = "fac-name", FacilityName = "Ward 17150" },
            new FacilityModel { FacilityId = "fac-org", NhsnOrgId = "17150", FacilityName = "General" },
            new FacilityModel { FacilityId = "fac-other", NhsnOrgId = "99999", FacilityName = "Other 17150" }
        ]);

        Assert.True(resolution.Matched);
        Assert.Equal("fac-org", resolution.FacilityId);
    }

    [Fact]
    public async Task An_exact_facility_id_is_not_treated_as_an_org_id()
    {
        var resolution = await Resolve(
        [
            new FacilityModel { FacilityId = "17150", FacilityName = "Numeric Id" },
            new FacilityModel { FacilityId = "fac-org", NhsnOrgId = "17150", FacilityName = "General" }
        ]);

        Assert.True(resolution.Matched);
        Assert.Equal("17150", resolution.FacilityId);
    }

    [Fact]
    public async Task Several_matches_without_one_exact_org_id_ask_for_a_facility_id()
    {
        var resolution = await Resolve(
        [
            new FacilityModel { FacilityId = "fac-a", FacilityName = "17150 East" },
            new FacilityModel { FacilityId = "fac-b", FacilityName = "17150 West" }
        ]);

        Assert.False(resolution.Matched);
        Assert.Contains("fac-a", resolution.Note, StringComparison.Ordinal);
        Assert.Contains("fac-b", resolution.Note, StringComparison.Ordinal);
        Assert.Null(resolution.FacilityId);
    }

    [Fact]
    public async Task No_match_says_so_and_does_not_pick_a_facility()
    {
        var resolution = await Resolve([]);

        Assert.False(resolution.Matched);
        Assert.Contains("No facility has NHSN Org ID 17150", resolution.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unreachable_facility_search_does_not_pick_a_facility()
    {
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = _ => Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>>
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            })
        });
        var lookup = new FacilityTestLookup(facilities, NullLogger<FacilityTestLookup>.Instance);

        var resolution = await lookup.ResolveOrgIdAsync("17150", CancellationToken.None);

        Assert.False(resolution.Reachable);
        Assert.False(resolution.Matched);
        Assert.Contains("could not be reached", resolution.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deleted_facility_match_still_searches_reports_by_that_facility_id()
    {
        string? searched = null;
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = args =>
            {
                Assert.Equal("17150", args![5]);
                Assert.Equal(FacilityLabelRules.OrgSearchPageSize, args[3]);
                Assert.True(Assert.IsType<bool>(args[6]));
                return Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>>
                {
                    StatusCode = StatusCodes.Status200OK,
                    Body = new PagedConfigModel<FacilityModel>
                    {
                        Records =
                        [
                            new FacilityModel { FacilityId = "gone-1", NhsnOrgId = "17150", FacilityName = "Closed", IsDeleted = true }
                        ],
                        Metadata = new PaginationMetadata(1, 1, 1)
                    }
                });
            }
        });
        var reports = Stub.Create<IReportServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitySchedulesAsync"] = args =>
            {
                searched = ((ReportScheduleSearch)args![0]!).FacilityId;
                return Task.FromResult(new LinkApiResponse<PagedConfigModel<ReportScheduleApiModel>>
                {
                    StatusCode = StatusCodes.Status204NoContent
                });
            }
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
        var controller = new ReportsController(
            service,
            null!,
            new FacilityTestLookup(facilities, NullLogger<FacilityTestLookup>.Instance),
            features,
            null!,
            null!);

        var result = await controller.Index(new ReportsListQuery { FacilityId = "17150" }, CancellationToken.None);

        Assert.Equal("gone-1", searched);
        var page = Assert.IsType<ReportsListModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("gone-1", page.Query.FacilityId);
        Assert.True(string.IsNullOrWhiteSpace(page.ScopeNote));
    }

    [Fact]
    public void The_reports_grid_shows_the_label_and_still_links_the_facility_id()
    {
        var text = File.ReadAllText(RepoFile("DotNet/Link.UI/Views/Reports/Index.cshtml"));
        Assert.Contains("Facility ID or NHSN Org ID", text, StringComparison.Ordinal);
        Assert.Contains("report.FacilityLabel", text, StringComparison.Ordinal);
        Assert.Contains("id = report.FacilityId", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SortRoute(\"NhsnOrgId\")", text, StringComparison.Ordinal);
    }

    private static Task<FacilityOrgResolution> Resolve(IReadOnlyList<FacilityModel> records)
    {
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = args =>
            {
                Assert.Equal("17150", args![5]);
                Assert.Equal(FacilityLabelRules.OrgSearchPageSize, args[3]);
                Assert.True(Assert.IsType<bool>(args[6]));
                var body = records.Count == 0
                    ? null
                    : new PagedConfigModel<FacilityModel> { Records = records.ToList(), Metadata = new PaginationMetadata(records.Count, 1, records.Count) };
                return Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>>
                {
                    StatusCode = records.Count == 0 ? StatusCodes.Status204NoContent : StatusCodes.Status200OK,
                    Body = body
                });
            }
        });
        var lookup = new FacilityTestLookup(facilities, NullLogger<FacilityTestLookup>.Instance);
        return lookup.ResolveOrgIdAsync("17150", CancellationToken.None);
    }

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DotNet", "Link.UI", "Link.UI.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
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
