using LantanaGroup.Link.DMRP.Business;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Controllers;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Repository.Context;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using System.Net;
using System.Text.Json.Nodes;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Tenant;

/// <summary>
/// LEGLINK-1713: GET /api/Facility over HTTP, through the real MVC model binding. Calling the action
/// method directly cannot see the defect these cover: the vendor filter was a complex parameter, which
/// an <c>[ApiController]</c> reads from the request body, so <c>vendor.id</c> on the query string was
/// never bound and every facility came back.
/// </summary>
[Trait("Category", "UnitTests")]
public class FacilityListApiTests : IClassFixture<FacilityListApiFactory>
{
    /// <summary>The query string the Admin UI's tenant list sends, less the vendor.</summary>
    private const string AdminUiQuery =
        "facilityId=&facilityName=&sortBy=FacilityId&sortOrder=0&pageSize=50&pageNumber=1&includeDeleted=false";

    private readonly FacilityListApiFactory _factory;

    public FacilityListApiTests(FacilityListApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<JsonObject> GetPage(string query)
    {
        var response = await _factory.CreateClient().GetAsync($"/api/Facility?{query}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200 but got {(int)response.StatusCode}: {body}");
        return JsonNode.Parse(body)!.AsObject();
    }

    private static List<string> FacilityIds(JsonObject page) =>
        page["records"]!.AsArray().Select(record => record!["facilityId"]!.GetValue<string>()).ToList();

    [Fact]
    public async Task VendorId_OnTheQueryString_ReturnsOnlyThatVendorsFacilities()
    {
        var page = await GetPage($"{AdminUiQuery}&vendor.id={_factory.EpicVendorId}");

        Assert.Equal(["epic-one", "epic-two"], FacilityIds(page));
        Assert.All(page["records"]!.AsArray(),
            record => Assert.Equal(_factory.EpicVendorId.ToString(), record!["vendor"]!["id"]!.GetValue<string>()));
        Assert.Equal(2, page["metadata"]!["totalCount"]!.GetValue<long>());
    }

    [Fact]
    public async Task NoVendorId_ReturnsEveryFacility()
    {
        var page = await GetPage(AdminUiQuery);

        Assert.Equal(["cerner-one", "epic-one", "epic-two", "no-vendor"], FacilityIds(page));
    }

    [Fact]
    public async Task VendorWithNoFacilities_AnswersOkWithAnEmptyPage()
    {
        var page = await GetPage($"{AdminUiQuery}&vendor.id={_factory.UnusedVendorId}");

        Assert.Empty(page["records"]!.AsArray());

        // The metadata is why this is not a 204: the caller renders its paging from it.
        var metadata = page["metadata"]!;
        Assert.Equal(0, metadata["totalCount"]!.GetValue<long>());
        Assert.Equal(0, metadata["totalPages"]!.GetValue<long>());
        Assert.Equal(50, metadata["pageSize"]!.GetValue<int>());
        Assert.Equal(1, metadata["pageNumber"]!.GetValue<int>());
    }

    [Fact]
    public async Task VendorId_ThatIsNotAGuid_IsRejected()
    {
        var response = await _factory.CreateClient().GetAsync($"/api/Facility?{AdminUiQuery}&vendor.id=epic");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

/// <summary>
/// The real <see cref="FacilityController"/> and <see cref="FacilityQueries"/> behind the MVC pipeline,
/// over an in-memory database. Everything the list endpoint does not touch is a mock.
/// </summary>
public sealed class FacilityListApiFactory : WebApplicationFactory<FacilityListApiFactory.ApiTestMarker>
{
    private readonly string _databaseName = $"facility-list-{Guid.NewGuid():N}";

    public Guid EpicVendorId { get; } = Guid.NewGuid();
    public Guid CernerVendorId { get; } = Guid.NewGuid();
    public Guid UnusedVendorId { get; } = Guid.NewGuid();

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.UseContentRoot(AppContext.BaseDirectory);
        var host = base.CreateHost(builder);

        using var scope = host.Services.CreateScope();
        Seed(scope.ServiceProvider.GetRequiredService<TenantDbContext>());

        return host;
    }

    protected override IHostBuilder CreateHostBuilder()
    {
        return Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddDbContext<TenantDbContext>(options => options.UseInMemoryDatabase(_databaseName));
                        services.AddScoped<IFacilityQueries>(provider => new FacilityQueries(
                            provider.GetRequiredService<TenantDbContext>(),
                            Mock.Of<IEntityRepository<Facility>>()));

                        services.AddSingleton(Mock.Of<IFacilityManager>());
                        services.AddSingleton(Mock.Of<IFacilityOperations>());
                        services.AddSingleton(Mock.Of<IKafkaProducerFactory<string, GenerateReportValue>>());
                        services.AddSingleton(Mock.Of<ICreateSystemToken>());
                        services.AddHttpClient();

                        services
                            .AddControllers()
                            .AddApplicationPart(typeof(FacilityController).Assembly);

                        // The controller carries [Authorize(Policy = IsLinkAdmin)]. These tests are about
                        // binding, so the policy is registered as an always-satisfied one rather than
                        // standing up real authentication.
                        services.AddAuthorization(options =>
                            options.AddPolicy(PolicyNames.IsLinkAdmin, policy => policy.RequireAssertion(_ => true)));
                        services.AddProblemDetails();
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseAuthorization();
                        app.UseEndpoints(endpoints => endpoints.MapControllers());
                    });
            });
    }

    private void Seed(TenantDbContext context)
    {
        var epic = new Vendor { Id = EpicVendorId, Name = "Epic" };
        var cerner = new Vendor { Id = CernerVendorId, Name = "Cerner" };
        var unused = new Vendor { Id = UnusedVendorId, Name = "Unused" };

        // Two versions of Epic: the filter is on the vendor, so a facility on either one matches.
        var epicVersion = Version(epic, "2025");
        var epicNewerVersion = Version(epic, "2026");
        var cernerVersion = Version(cerner, "2026");
        context.VendorVersions.AddRange(epicVersion, epicNewerVersion, cernerVersion, Version(unused, "2026"));

        context.Facilities.AddRange(
            Facility("epic-one", epicVersion.Id),
            Facility("epic-two", epicNewerVersion.Id),
            Facility("cerner-one", cernerVersion.Id),
            Facility("no-vendor", null));

        context.SaveChanges();
    }

    private static VendorVersion Version(Vendor vendor, string version) => new()
    {
        Id = Guid.NewGuid(),
        VendorId = vendor.Id,
        Vendor = vendor,
        Version = version
    };

    private static Facility Facility(string facilityId, Guid? vendorVersionId) => new()
    {
        Id = Guid.NewGuid(),
        FacilityId = facilityId,
        FacilityName = facilityId,
        TimeZone = "UTC",
        VendorVersionId = vendorVersionId,
        ScheduledReports = new ScheduledReportModel
        {
            Daily = Array.Empty<string>(),
            Weekly = Array.Empty<string>(),
            Monthly = Array.Empty<string>()
        },
        CreateDate = DateTime.UtcNow
    };

    public sealed class ApiTestMarker { }
}
