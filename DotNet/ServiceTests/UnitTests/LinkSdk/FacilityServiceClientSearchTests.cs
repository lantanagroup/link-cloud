using System.Text;
using Flurl.Http.Testing;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.LinkSdk;

[Trait("Category", "UnitTests")]
public class FacilityServiceClientSearchTests
{
    private const string PageJson =
        "{\"records\":[],\"metadata\":{\"pageSize\":10,\"pageNumber\":1,\"totalCount\":0,\"totalPages\":0}}";

    [Fact]
    public async Task SearchFacilitiesPageAsync_Default_OmitsSearchAndDeleted()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchFacilitiesPageAsync();

        var query = new Uri(Assert.Single(http.CallLog).Request.Url.ToString()).Query;
        Assert.Contains("pageSize=10", query, StringComparison.Ordinal);
        Assert.Contains("pageNumber=1", query, StringComparison.Ordinal);
        Assert.DoesNotContain("facilityName", query, StringComparison.Ordinal);
        Assert.DoesNotContain("includeDeleted", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchFacilitiesPageAsync_SearchAndDeleted_AreQueryParameters()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchFacilitiesPageAsync(
            isTest: false,
            sortBy: "NhsnOrgId",
            sortOrder: "Ascending",
            pageSize: 25,
            pageNumber: 2,
            search: "17150",
            includeDeleted: true);

        var query = new Uri(Assert.Single(http.CallLog).Request.Url.ToString()).Query;
        Assert.Contains("pageSize=25", query, StringComparison.Ordinal);
        Assert.Contains("pageNumber=2", query, StringComparison.Ordinal);
        Assert.Contains("isTest=False", query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sortBy=NhsnOrgId", query, StringComparison.Ordinal);
        Assert.Contains("sortOrder=Ascending", query, StringComparison.Ordinal);
        Assert.Contains("facilityName=17150", query, StringComparison.Ordinal);
        Assert.Contains("includeDeleted=True", query, StringComparison.OrdinalIgnoreCase);
    }

    private static FacilityServiceClient CreateClient() =>
        new(
            Options.Create(new ServiceRegistry
            {
                TenantService = new TenantServiceRegistration { TenantServiceUrl = "http://link.test" }
            }),
            Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = true }),
            Options.Create(new LinkTokenServiceSettings { SigningKey = "test" }),
            new Mock<ICreateSystemToken>().Object);
}
