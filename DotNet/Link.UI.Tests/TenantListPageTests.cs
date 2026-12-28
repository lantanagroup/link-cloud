using System.Reflection;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using Link.UI.Controllers;
using Link.UI.Models;
using Link.UI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Link.UI.Tests;

public class TenantListPageTests
{
    [Fact]
    public async Task The_list_asks_for_one_page_and_shows_the_org_id()
    {
        var seen = new List<object?[]?>();
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = args =>
            {
                seen.Add(args);
                return Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>>
                {
                    StatusCode = StatusCodes.Status200OK,
                    Body = new PagedConfigModel<FacilityModel>
                    {
                        Records =
                        [
                            new FacilityModel
                            {
                                FacilityId = "fac-1",
                                FacilityName = "General",
                                NhsnOrgId = "17150",
                                IsTest = false,
                                IsDeleted = false
                            }
                        ],
                        Metadata = new PaginationMetadata(25, 1, 1)
                    }
                });
            }
        });

        var model = await Index(facilities, automation: true, scope: "real", search: "17150", includeDeleted: true, sortBy: "NhsnOrgId", sortOrder: "Descending", page: 2, pageSize: 50);

        var call = Assert.Single(seen);
        Assert.False((bool?)call![0]);
        Assert.Equal("NhsnOrgId", call[1]);
        Assert.Equal("Descending", call[2]);
        Assert.Equal(50, call[3]);
        Assert.Equal(2, call[4]);
        Assert.Equal("17150", call[5]);
        Assert.True((bool)call[6]!);
        Assert.True(model.LoadedSuccessfully);
        var row = Assert.Single(model.Tenants);
        Assert.Equal("17150", row.NhsnOrgId);
        Assert.Equal("General", row.DisplayName);
        Assert.Equal(1, model.TotalCount);
    }

    [Theory]
    [InlineData(false, "automation", null)]
    [InlineData(true, "automation", true)]
    [InlineData(true, "all", null)]
    public async Task Automation_scope_sets_the_test_filter(bool automation, string? scope, bool? isTest)
    {
        bool? seen = false;
        var called = false;
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = args =>
            {
                called = true;
                seen = (bool?)args![0];
                return Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>> { StatusCode = StatusCodes.Status204NoContent });
            }
        });

        var model = await Index(facilities, automation, scope, search: null, includeDeleted: false, sortBy: null, sortOrder: null, page: 1, pageSize: 0);

        Assert.True(called);
        Assert.Equal(isTest, seen);
        Assert.True(model.LoadedSuccessfully);
        Assert.Empty(model.Tenants);
        Assert.Equal(0, model.TotalCount);
    }

    [Fact]
    public async Task An_empty_page_is_the_same_empty_list_as_no_content()
    {
        // Tenant answers a search that matches nothing with 200 and no records (LEGLINK-1713).
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = _ => Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>>
            {
                StatusCode = StatusCodes.Status200OK,
                Body = new PagedConfigModel<FacilityModel>
                {
                    Records = [],
                    Metadata = new PaginationMetadata(25, 3, 0)
                }
            })
        });

        var model = await Index(facilities, automation: false, scope: null, search: "nothing matches", includeDeleted: false, sortBy: "FacilityId", sortOrder: "Ascending", page: 3, pageSize: 25);

        Assert.True(model.LoadedSuccessfully);
        Assert.Empty(model.Tenants);
        Assert.Equal(0, model.TotalCount);
        Assert.Equal(0, model.TotalPages);
        Assert.Equal(1, model.Page);
        Assert.Equal("nothing matches", model.Search);
    }

    [Fact]
    public async Task An_unknown_sort_and_page_size_are_clamped_before_the_call()
    {
        object?[]? seen = null;
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = args =>
            {
                seen = args;
                return Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>> { StatusCode = StatusCodes.Status204NoContent });
            }
        });

        await Index(facilities, automation: false, scope: null, search: "  ", includeDeleted: false, sortBy: "CreateDate", sortOrder: "sideways", page: 0, pageSize: 15);

        Assert.NotNull(seen);
        Assert.Equal("FacilityName", seen![1]);
        Assert.Equal("Ascending", seen[2]);
        Assert.Equal(TenantListRules.DefaultPageSize, seen[3]);
        Assert.Equal(1, seen[4]);
    }

    [Fact]
    public async Task A_failed_facility_page_keeps_the_error_view()
    {
        var facilities = Stub.Create<IFacilityServiceClient>(new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal)
        {
            ["SearchFacilitiesPageAsync"] = _ => Task.FromResult(new LinkApiResponse<PagedConfigModel<FacilityModel>>
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            })
        });

        var model = await Index(facilities, automation: false, scope: null, search: "general", includeDeleted: false, sortBy: "FacilityId", sortOrder: "Ascending", page: 1, pageSize: 25);

        Assert.False(model.LoadedSuccessfully);
        Assert.Contains("HTTP 503", model.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal("FacilityId", model.SortBy);
    }

    [Fact]
    public void The_tenant_view_has_an_org_id_column_and_sort_links()
    {
        var text = File.ReadAllText(RepoFile("DotNet/Link.UI/Views/Tenants/Index.cshtml"));
        Assert.Contains("NHSN Org ID", text, StringComparison.Ordinal);
        Assert.Contains("SortRoute(\"NhsnOrgId\")", text, StringComparison.Ordinal);
        Assert.Contains("SortRoute(\"FacilityName\")", text, StringComparison.Ordinal);
        Assert.Contains("SortRoute(\"FacilityId\")", text, StringComparison.Ordinal);
        Assert.Contains("Name, facility id, or NHSN org id", text, StringComparison.Ordinal);
        Assert.Contains("name=\"sortBy\"", text, StringComparison.Ordinal);
        Assert.Contains("name=\"sortOrder\"", text, StringComparison.Ordinal);
    }

    private static async Task<TenantListViewModel> Index(
        IFacilityServiceClient facilities,
        bool automation,
        string? scope,
        string? search,
        bool includeDeleted,
        string? sortBy,
        string? sortOrder,
        int page,
        int pageSize)
    {
        var controller = new TenantsController(
            facilities,
            null!,
            null!,
            null!,
            Options.Create(new LinkUiFeatureOptions { AutomationEnabled = automation }),
            NullLogger<TenantsController>.Instance);
        var result = await controller.Index(new TenantListQueryParameters { Search = search, IncludeDeleted = includeDeleted, Scope = scope, SortBy = sortBy, SortOrder = sortOrder, Page = page, PageSize = pageSize }, CancellationToken.None);
        var view = Assert.IsType<ViewResult>(result);
        return Assert.IsType<TenantListViewModel>(view.Model);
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
