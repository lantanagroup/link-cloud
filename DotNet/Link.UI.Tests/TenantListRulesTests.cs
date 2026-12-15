using Link.UI.Services;
using Xunit;

namespace Link.UI.Tests;

public class TenantListRulesTests
{
    [Theory]
    [InlineData(false, "automation", null)]
    [InlineData(false, "real", null)]
    [InlineData(true, "automation", true)]
    [InlineData(true, "real", false)]
    [InlineData(true, "all", null)]
    [InlineData(true, null, null)]
    public void Scope_maps_to_the_test_filter(bool automationOn, string? scope, bool? isTest)
    {
        Assert.Equal(isTest, TenantListRules.IsTestFilter(automationOn, scope));
    }

    [Fact]
    public void Sort_stays_on_the_whitelist_and_page_size_stays_bounded()
    {
        Assert.Equal("FacilityName", TenantListRules.NormalizeSort("createdate"));
        Assert.Equal("NhsnOrgId", TenantListRules.NormalizeSort("nhsnorgid"));
        Assert.Equal("Ascending", TenantListRules.NormalizeOrder("nope"));
        Assert.Equal("Descending", TenantListRules.NormalizeOrder("descending"));
        Assert.Equal(TenantListRules.DefaultPageSize, TenantListRules.ClampPageSize(15));
        Assert.Equal(100, TenantListRules.ClampPageSize(100));
        Assert.Equal(1, TenantListRules.ClampPage(0));
    }

    [Fact]
    public void Paging_links_keep_search_sort_scope_and_deleted()
    {
        var route = TenantListRules.Route("17150", includeDeleted: true, "real", "NhsnOrgId", "Descending", page: 2, pageSize: 50);

        Assert.Equal("17150", route["search"]);
        Assert.Equal("true", route["includeDeleted"]);
        Assert.Equal("real", route["scope"]);
        Assert.Equal("NhsnOrgId", route["sortBy"]);
        Assert.Equal("Descending", route["sortOrder"]);
        Assert.Equal("2", route["page"]);
        Assert.Equal("50", route["pageSize"]);
    }

    [Fact]
    public void The_next_click_on_the_same_column_reverses_the_order()
    {
        Assert.Equal("Descending", TenantListRules.NextOrder("FacilityName", "Ascending", "FacilityName"));
        Assert.Equal("Ascending", TenantListRules.NextOrder("FacilityName", "Descending", "FacilityName"));
        Assert.Equal("Ascending", TenantListRules.NextOrder("FacilityName", "Ascending", "FacilityId"));
    }
}
