using LantanaGroup.Link.DMRP.Business;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Controllers;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Repository.Context;
using LantanaGroup.Link.Tenant.Models;
using LantanaGroup.Link.Tenant.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using System.Net;
using System.Text.Json;
using Xunit.Abstractions;
using static LantanaGroup.Link.Shared.Application.Extensions.Security.BackendAuthenticationServiceExtension;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Tenant;

[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class FacilityControllerTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly TenantIntegrationTestFixture _fixture;
    private readonly IServiceScope _scope;
    private readonly FacilityController _controller;
    private readonly TenantDbContext _dbContext;

    /// <summary>
    /// Real MVC services, so the controller's problem responses are built by the actual
    /// <see cref="ProblemDetailsFactory"/>. The fixture registers no MVC services of its own, and
    /// <c>ControllerBase.Problem</c> resolves the factory rather than constructing one.
    /// </summary>
    private static readonly IServiceProvider MvcServices = BuildMvcServices();

    private static IServiceProvider BuildMvcServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        return services.BuildServiceProvider();
    }

    public FacilityControllerTests(TenantIntegrationTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;

        // Resolve scoped services from a per-test scope rather than the root provider, so the
        // tests pass under DI scope validation (enabled when DOTNET_ENVIRONMENT=Development).
        _scope = fixture.ServiceProvider.CreateScope();
        var sp = _scope.ServiceProvider;
        _dbContext = sp.GetRequiredService<TenantDbContext>();

        var logger = sp.GetRequiredService<ILogger<FacilityController>>();
        var scheduleService = sp.GetRequiredService<ScheduleService>();

        // The controller calls into ScheduleService, whose Quartz scheduler is only initialized in
        // StartAsync. Start it here so these tests don't depend on another test class (e.g.
        // ScheduleServiceTests) having started the shared singleton first. StartAsync is idempotent.
        scheduleService.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        var producerFactory = sp.GetRequiredService<IKafkaProducerFactory<string, GenerateReportValue>>();
        var serviceRegistry = sp.GetRequiredService<IOptions<ServiceRegistry>>();
        var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
        var linkTokenServiceConfig = sp.GetRequiredService<IOptions<LinkTokenServiceSettings>>();
        var createSystemToken = sp.GetRequiredService<ICreateSystemToken>();
        var linkBearerServiceOptions = sp.GetRequiredService<IOptions<LinkBearerServiceOptions>>();
        var queries = sp.GetRequiredService<IFacilityQueries>();
        var manager = sp.GetRequiredService<IFacilityManager>();
        var facilityOperations = sp.GetRequiredService<IFacilityOperations>();

        _controller = new FacilityController(logger, manager, queries, facilityOperations, producerFactory, serviceRegistry, httpClientFactory, linkTokenServiceConfig, createSystemToken, linkBearerServiceOptions);

        // Set HttpContext
        var httpContext = new DefaultHttpContext();
        httpContext.RequestAborted = CancellationToken.None;
        _controller.ControllerContext = new ControllerContext()
        {
            HttpContext = httpContext
        };
        _controller.ProblemDetailsFactory = MvcServices.GetRequiredService<ProblemDetailsFactory>();

        Quartz.Logging.LogProvider.SetCurrentLogProvider(new NoOpQuartzLogProvider());

    }

    public void Dispose() => _scope.Dispose();

    private async Task<VendorVersion> CreateVendorVersionAsync()
    {
        var vendor = new Vendor
        {
            Id = Guid.NewGuid(),
            Name = $"Vendor-{Guid.NewGuid():N}"
        };
        var vendorVersion = new VendorVersion
        {
            Id = Guid.NewGuid(),
            VendorId = vendor.Id,
            Version = "test"
        };

        await _dbContext.Vendors.AddAsync(vendor);
        await _dbContext.VendorVersions.AddAsync(vendorVersion);
        await _dbContext.SaveChangesAsync();

        return vendorVersion;
    }

    [Fact]
    public async Task GetFacilities_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Get Facilities Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        var result = await _controller.GetFacilities(facilityId, facilityName, null, null, null, null, 10, 1, false, null, CancellationToken.None);

        var okResult = result.Result as OkObjectResult;
        var value = okResult.Value as PagedConfigModel<FacilityModel>;
        Assert.True(value.Records.Count > 0);
    }

    [Fact]
    public async Task GetFacilityList_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Get List Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        var result = await _controller.GetFacilityList(facilityId);
        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.IsType<Dictionary<string, string>>(okResult.Value);
    }

    [Fact]
    public async Task StoreFacility_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Store Test {facilityId}";
        var vendorVersion = await CreateVendorVersionAsync();
        var facilityConfig = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            Vendor = new VendorModel
            {
                Id = vendorVersion.VendorId,
                Name = vendorVersion.Vendor!.Name
            },
            VendorVersionId = vendorVersion.Id,
            ScheduledReports = new TenantScheduledReportConfig { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };

        var result = await _controller.StoreFacility(facilityConfig, CancellationToken.None);
        var createdResult = Assert.IsType<CreatedResult>(result);
        var createdFacility = Assert.IsType<FacilityModel>(createdResult.Value);
        var storedFacility = await _dbContext.Facilities.AsNoTracking().SingleAsync(facility => facility.FacilityId == facilityId);

        Assert.Equal(vendorVersion.Id, storedFacility.VendorVersionId);
        Assert.Equal(vendorVersion.Id, createdFacility.VendorVersionId);
    }

    [Fact]
    public async Task StoreAndPutFacility_NhsnOrgId_RoundTripsThroughTheDatabase()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityConfig = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = $"Org Id Test {facilityId}",
            NhsnOrgId = "01234",
            TimeZone = "America/Chicago",
            ScheduledReports = new TenantScheduledReportConfig { Daily = [], Weekly = [], Monthly = [] }
        };

        var created = Assert.IsType<CreatedResult>(await _controller.StoreFacility(facilityConfig, CancellationToken.None));

        Assert.Equal("01234", Assert.IsType<FacilityModel>(created.Value).NhsnOrgId);
        Assert.Equal("01234", (await _dbContext.Facilities.AsNoTracking()
            .SingleAsync(facility => facility.FacilityId == facilityId)).NhsnOrgId);

        facilityConfig.NhsnOrgId = "";

        var putResult = await _controller.PutFacility(facilityId, facilityConfig, CancellationToken.None);

        var updated = Assert.IsType<FacilityModel>(Assert.IsType<OkObjectResult>(putResult.Result).Value);
        Assert.Null(updated.NhsnOrgId);
        Assert.Null((await _dbContext.Facilities.AsNoTracking()
            .SingleAsync(facility => facility.FacilityId == facilityId)).NhsnOrgId);
    }

    [Fact]
    public async Task PutFacility_NhsnOrgIdLeftOut_KeepsTheStoredOrgId()
    {
        var facilityId = Guid.NewGuid().ToString();
        var orgId = await UnusedFiveDigitIdAsync();
        Assert.IsType<CreatedResult>(
            await _controller.StoreFacility(OrgIdFacility(facilityId, orgId), CancellationToken.None));

        var result = await _controller.PutFacility(facilityId, RenameWithoutOrgId(facilityId), CancellationToken.None);

        var updated = Assert.IsType<FacilityModel>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal("Renamed", updated.FacilityName);
        Assert.Equal(orgId, updated.NhsnOrgId);
        Assert.Equal(orgId, (await _dbContext.Facilities.AsNoTracking()
            .SingleAsync(facility => facility.FacilityId == facilityId)).NhsnOrgId);
    }

    [Fact]
    public async Task PutFacility_NhsnOrgIdLeftOutAndFacilityIdIsAnotherFacilitysOrgId_Updates()
    {
        var facilityId = await UnusedFiveDigitIdAsync();
        var orgId = await UnusedFiveDigitIdAsync(facilityId);
        Assert.IsType<CreatedResult>(
            await _controller.StoreFacility(OrgIdFacility(facilityId, orgId), CancellationToken.None));
        var other = OrgIdFacility($"other-{Guid.NewGuid():N}", facilityId);
        Assert.IsType<CreatedResult>(await _controller.StoreFacility(other, CancellationToken.None));

        var result = await _controller.PutFacility(facilityId, RenameWithoutOrgId(facilityId), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
    }

    /// <summary>
    /// A 5-digit id no stored facility uses as its facility id or org id. The fixture's database keeps every
    /// facility earlier tests created, and the tests in this collection run one at a time.
    /// </summary>
    private async Task<string> UnusedFiveDigitIdAsync(params string[] alsoTaken)
    {
        while (true)
        {
            var id = Random.Shared.Next(10000, 100000).ToString();
            if (alsoTaken.Contains(id))
            {
                continue;
            }

            var taken = await _dbContext.Facilities
                .AsNoTracking()
                .AnyAsync(facility => facility.FacilityId == id || facility.NhsnOrgId == id);
            if (!taken)
            {
                return id;
            }
        }
    }

    // Built from JSON: a body with the field missing can't be written as an object initializer.
    private static FacilityModel RenameWithoutOrgId(string facilityId)
    {
        return JsonSerializer.Deserialize<FacilityModel>(
            $$"""
              {
                "facilityId": "{{facilityId}}",
                "facilityName": "Renamed",
                "timeZone": "America/Chicago",
                "scheduledReports": { "daily": [], "weekly": [], "monthly": [] }
              }
              """)!;
    }

    [Fact]
    public async Task StoreFacility_OrgIdIsAnotherFacilitysFacilityId_ReturnsBadRequest()
    {
        // The other facility has no org id, so it submits under its facility id.
        var orgId = Random.Shared.Next(10000, 100000).ToString();
        var first = OrgIdFacility(orgId, null);
        Assert.IsType<CreatedResult>(await _controller.StoreFacility(first, CancellationToken.None));

        var second = OrgIdFacility($"{orgId}-hfhs-{Guid.NewGuid():N}", orgId);
        var result = await _controller.StoreFacility(second, CancellationToken.None);

        Assert.Equal(400, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.False(await _dbContext.Facilities.AnyAsync(facility => facility.FacilityId == second.FacilityId));
    }

    [Fact]
    public async Task StoreFacility_OrgIdIsAnotherFacilitysOrgId_ReturnsBadRequest()
    {
        var orgId = Random.Shared.Next(10000, 100000).ToString();
        var first = OrgIdFacility($"first-{Guid.NewGuid():N}", orgId);
        Assert.IsType<CreatedResult>(await _controller.StoreFacility(first, CancellationToken.None));

        var second = OrgIdFacility($"second-{Guid.NewGuid():N}", orgId);
        var result = await _controller.StoreFacility(second, CancellationToken.None);

        Assert.Equal(400, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task PutFacility_BodyFacilityIdDiffersFromRoute_ReturnsBadRequestAndChangesNothing()
    {
        var target = OrgIdFacility($"target-{Guid.NewGuid():N}", null);
        Assert.IsType<CreatedResult>(await _controller.StoreFacility(target, CancellationToken.None));

        var body = OrgIdFacility($"other-{Guid.NewGuid():N}", null);
        body.FacilityName = "Renamed through a mismatched body";

        var result = await _controller.PutFacility(target.FacilityId!, body, CancellationToken.None);

        Assert.Equal(400, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        var stored = await _dbContext.Facilities.AsNoTracking().SingleAsync(f => f.FacilityId == target.FacilityId);
        Assert.Equal(target.FacilityName, stored.FacilityName);
    }

    private static FacilityModel OrgIdFacility(string facilityId, string? nhsnOrgId)
    {
        return new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = $"Org Id Uniqueness {facilityId}",
            NhsnOrgId = nhsnOrgId,
            TimeZone = "America/Chicago",
            ScheduledReports = new TenantScheduledReportConfig { Daily = [], Weekly = [], Monthly = [] }
        };
    }

    [Fact]
    public async Task StoreFacility_InvalidNhsnOrgId_ReturnsBadRequest()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityConfig = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = $"Bad Org Id Test {facilityId}",
            NhsnOrgId = "17150-hfhs",
            TimeZone = "America/Chicago",
            ScheduledReports = new TenantScheduledReportConfig { Daily = [], Weekly = [], Monthly = [] }
        };

        var result = await _controller.StoreFacility(facilityConfig, CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(400, problem.StatusCode);
        Assert.False(await _dbContext.Facilities.AnyAsync(facility => facility.FacilityId == facilityId));
    }

    [Fact]
    public async Task PutFacility_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Put Test {facilityId}";
        var vendorVersion = await CreateVendorVersionAsync();
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        var updateConfig = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = "Updated Name",
            TimeZone = "America/New_York",
            Vendor = new VendorModel
            {
                Id = vendorVersion.VendorId,
                Name = vendorVersion.Vendor!.Name
            },
            VendorVersionId = vendorVersion.Id,
            ScheduledReports = new TenantScheduledReportConfig { Daily = new string[] { "NewReport" }, Weekly = new string[] { }, Monthly = new string[] { } }
        };

        var result = await _controller.PutFacility(facilityId, updateConfig, CancellationToken.None);
        var actionResult = result.Result as IActionResult;
        var objectResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(200, objectResult.StatusCode);
        var updatedFacility = Assert.IsType<FacilityModel>(objectResult.Value);
        var storedFacility = await _dbContext.Facilities.AsNoTracking().SingleAsync(facility => facility.FacilityId == facilityId);

        Assert.Equal(vendorVersion.Id, storedFacility.VendorVersionId);
        Assert.Equal(vendorVersion.Id, updatedFacility.VendorVersionId);
    }

    [Fact]
    public async Task DeleteFacility_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Delete Controller Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        var result = await _controller.DeleteFacility(facilityId, CancellationToken.None);
        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task SoftDeleteFacility_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Soft Delete Controller Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        var result = await _controller.SoftDeleteFacility(facilityId, CancellationToken.None);
        Assert.IsType<NoContentResult>(result);
    }

    /// <summary>
    /// Every client error answers with RFC 7807 problem details rather than a bare string, so the
    /// assertion has to look at <see cref="ProblemDetails.Detail"/>. A result whose value is still a
    /// string would satisfy a <c>Contains</c> on <c>Value.ToString()</c> and hide the regression.
    /// </summary>
    private static ProblemDetails AssertProblem(IActionResult? result, int expectedStatusCode, string expectedDetail)
    {
        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(expectedStatusCode, objectResult.StatusCode);

        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(expectedStatusCode, problem.Status);
        Assert.Contains(expectedDetail, problem.Detail);

        return problem;
    }

    [Fact]
    public async Task SoftDeleteFacility_FacilityNotFound_ReturnsNotFound()
    {
        var nonExistentFacilityId = Guid.NewGuid().ToString();

        var result = await _controller.SoftDeleteFacility(nonExistentFacilityId, CancellationToken.None);

        AssertProblem(result, StatusCodes.Status404NotFound, "Not Found");
    }

    [Fact]
    public async Task RestoreFacility_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Restore Controller Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        var manager = _scope.ServiceProvider.GetRequiredService<IFacilityManager>();
        await manager.CreateAsync(facility, CancellationToken.None);

        // Soft delete the facility first
        await manager.SoftDeleteAsync(facilityId, CancellationToken.None);

        // Restore the facility
        var result = await _controller.RestoreFacility(facilityId, CancellationToken.None);
        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task RestoreFacility_FacilityNotFound_ReturnsNotFound()
    {
        var nonExistentFacilityId = Guid.NewGuid().ToString();

        var result = await _controller.RestoreFacility(nonExistentFacilityId, CancellationToken.None);

        AssertProblem(result, StatusCodes.Status404NotFound, "Not Found");
    }

    [Fact]
    public async Task RestoreFacility_FacilityNotDeleted_ReturnsBadRequest()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Restore Not Deleted Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        // Try to restore a facility that is not deleted
        var result = await _controller.RestoreFacility(facilityId, CancellationToken.None);

        AssertProblem(result, StatusCodes.Status400BadRequest, "is not deleted");
    }

    /// <summary>
    /// The endpoints reach the scheduler through <see cref="IFacilityOperations"/>, so the jobs are the
    /// only proof the scheduling half of each operation still runs. Asserting on the response alone
    /// would pass with the scheduling dropped entirely.
    /// </summary>
    [Fact]
    public async Task Facility_lifecycle_keeps_the_scheduled_jobs_in_step()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facility = new FacilityModel
        {
            FacilityId = facilityId,
            FacilityName = $"Scheduled Jobs Test {facilityId}",
            TimeZone = "America/Chicago",
            ScheduledReports = new TenantScheduledReportConfig
            {
                Daily = Array.Empty<string>(),
                Weekly = Array.Empty<string>(),
                Monthly = new[] { "NHSNAcuteCareHospitalMonthlyInitialPopulation" }
            }
        };

        Assert.IsType<CreatedResult>(await _controller.StoreFacility(facility, CancellationToken.None));
        Assert.True(await MonthlyJobExistsAsync(facilityId), "Creating a facility should schedule its jobs.");

        Assert.IsType<NoContentResult>(await _controller.SoftDeleteFacility(facilityId, CancellationToken.None));
        Assert.False(await MonthlyJobExistsAsync(facilityId), "Soft deleting a facility should remove its jobs.");

        Assert.IsType<NoContentResult>(await _controller.RestoreFacility(facilityId, CancellationToken.None));
        Assert.True(await MonthlyJobExistsAsync(facilityId), "Restoring a facility should recreate its jobs.");

        Assert.IsType<NoContentResult>(await _controller.DeleteFacility(facilityId, CancellationToken.None));
        Assert.False(await MonthlyJobExistsAsync(facilityId), "Deleting a facility should remove its jobs.");
    }

    private async Task<bool> MonthlyJobExistsAsync(string facilityId)
    {
        var scheduler = await _scope.ServiceProvider.GetRequiredService<ISchedulerFactory>().GetScheduler();

        return await scheduler.CheckExists(
            new JobKey($"{facilityId}-{ScheduleService.MONTHLY}", nameof(KafkaTopic.ReportScheduled)));
    }

    [Fact]
    public async Task GenerateAdHocReport_Success()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"AdHoc Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        var request = new AdHocReportRequest
        {
            ReportTypes = new List<string> { "TestReport" },
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow,
            PatientIds = new List<string>(),
            BypassSubmission = false
        };

        var result = await _controller.GenerateAdHocReport(facilityId, request);
        var actionResult = result.Result as IActionResult;
        var objectResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(200, objectResult.StatusCode);
        var response = Assert.IsType<GenerateAdhocReportResponse>(objectResult.Value);
        Assert.True(response.ReportId != default);
    }

    [Fact]
    public async Task RegenerateReport_Success()
    {
        var reportId = Guid.NewGuid().ToString();
        var facilityId = Guid.NewGuid().ToString();
        var facilityName = $"Regen Test {facilityId}";
        var facility = new Facility
        {
            FacilityId = facilityId,
            FacilityName = facilityName,
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        };
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(facility, CancellationToken.None);

        // Stub HttpClient response
        var handler = new StubHttpMessageHandler(new HttpResponseMessage
        {
            StatusCode = HttpStatusCode.OK,
            Content = new StringContent(JsonSerializer.Serialize(new ReportScheduleSummaryModel { FacilityId = facilityId, ReportId = reportId }))
        });
        var httpClient = new HttpClient(handler);

        var httpClientFactoryStub = new StubHttpClientFactory(httpClient);

        // Temporarily set the _httpClient to our stub factory
        typeof(FacilityController).GetField("_httpClient", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(_controller, httpClientFactoryStub);

        var request = new RegenerateReportRequest
        {
            ReportId = reportId,
            BypassSubmission = false
        };


        var result = await _controller.RegenerateReport(facilityId, request, CancellationToken.None);
        var actionResult = result.Result as IActionResult;
        var objectResult = Assert.IsType<OkObjectResult>(actionResult);
        Assert.Equal(200, objectResult.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GenerateAdHocReport_EmptyFacilityId_ReturnsBadRequest(string facilityId)
    {
        var request = new AdHocReportRequest
        {
            ReportTypes = new List<string> { "TestReport" },
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow,
            PatientIds = new List<string>(),
            BypassSubmission = false
        };

        var result = await _controller.GenerateAdHocReport(facilityId, request);
        var actionResult = result.Result as IActionResult;
        AssertProblem(actionResult, StatusCodes.Status400BadRequest, "FacilityId must be provided");
    }

    [Fact]
    public async Task GenerateAdHocReport_FacilityNotFound_ReturnsNotFound()
    {
        var request = new AdHocReportRequest
        {
            ReportTypes = new List<string> { "TestReport" },
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow,
            PatientIds = new List<string>(),
            BypassSubmission = false
        };

        var result = await _controller.GenerateAdHocReport(Guid.NewGuid().ToString(), request);
        var actionResult = result.Result as IActionResult;
        AssertProblem(actionResult, StatusCodes.Status404NotFound, "Facility does not exist");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RegenerateReport_EmptyFacilityId_ReturnsBadRequest(string facilityId)
    {
        var request = new RegenerateReportRequest { ReportId = "test-report-id", BypassSubmission = false };

        var result = await _controller.RegenerateReport(facilityId, request, CancellationToken.None);
        var actionResult = result.Result as IActionResult;
        AssertProblem(actionResult, StatusCodes.Status400BadRequest, "FacilityId must be provided");
    }

    [Fact]
    public async Task RegenerateReport_FacilityNotFound_ReturnsNotFound()
    {
        var request = new RegenerateReportRequest { ReportId = "test-report-id", BypassSubmission = false };

        var result = await _controller.RegenerateReport(Guid.NewGuid().ToString(), request, CancellationToken.None);
        var actionResult = result.Result as IActionResult;
        AssertProblem(actionResult, StatusCodes.Status404NotFound, "Facility does not exist");
    }

    // A rerun reads the resources a retention cleanup deletes (LEGLINK-1216).
    [Theory]
    [InlineData("Scrubbed", "The report's clinical data has been removed. The report cannot be rerun.")]
    [InlineData("PendingDeletion", "The report's clinical data is pending deletion. The report cannot be rerun.")]
    public async Task RegenerateReport_ClinicalDataUnavailable_ReturnsConflict(string retentionStatus, string expectedDetail)
    {
        var (facilityId, reportId) = await ArrangeRegenerateAsync(
            reportId => $"{{\"id\":\"{reportId}\",\"status\":\"Submitted\",\"retentionStatus\":\"{retentionStatus}\"}}");

        var result = await _controller.RegenerateReport(
            facilityId, new RegenerateReportRequest { ReportId = reportId, BypassSubmission = false }, CancellationToken.None);

        var problem = AssertProblem(result.Result, StatusCodes.Status409Conflict, expectedDetail);
        Assert.Equal("Conflict", problem.Title);
    }

    // A Report that predates the field sends no status, and an empty body is not a reason to refuse.
    [Theory]
    [InlineData("{\"id\":\"REPORT\",\"status\":\"Submitted\",\"retentionStatus\":\"None\"}")]
    [InlineData("{\"id\":\"REPORT\",\"status\":\"Submitted\"}")]
    [InlineData("")]
    public async Task RegenerateReport_ClinicalDataAvailable_IsNotRefused(string scheduleJson)
    {
        var (facilityId, reportId) = await ArrangeRegenerateAsync(reportId => scheduleJson.Replace("REPORT", reportId));

        var result = await _controller.RegenerateReport(
            facilityId, new RegenerateReportRequest { ReportId = reportId, BypassSubmission = false }, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
    }

    // The lookup of the report used to run on a timeout of its own, so a caller who had gone was still served:
    // the report was read and the rerun produced. Now the cancellation reaches the call to Report and comes
    // back out as a cancellation, not as a 500.
    [Fact]
    public async Task RegenerateReport_CallerGoesAwayDuringTheReportLookup_IsCancelled()
    {
        var (facilityId, reportId) = await ArrangeRegenerateAsync(_ => "{}");
        var handler = new WaitingHttpMessageHandler();
        typeof(FacilityController).GetField("_httpClient", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.SetValue(_controller, new StubHttpClientFactory(new HttpClient(handler)));
        using var caller = new CancellationTokenSource();

        var rerun = _controller.RegenerateReport(
            facilityId, new RegenerateReportRequest { ReportId = reportId, BypassSubmission = false }, caller.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        caller.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rerun.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    // Creates a facility and has Report answer the schedule lookup with the given JSON.
    private async Task<(string FacilityId, string ReportId)> ArrangeRegenerateAsync(Func<string, string> scheduleJson)
    {
        var reportId = Guid.NewGuid().ToString();
        var facilityId = Guid.NewGuid().ToString();
        await _scope.ServiceProvider.GetRequiredService<IFacilityManager>().CreateAsync(new Facility
        {
            FacilityId = facilityId,
            FacilityName = $"Regen Retention Test {facilityId}",
            TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = new string[] { }, Weekly = new string[] { }, Monthly = new string[] { } }
        }, CancellationToken.None);

        var handler = new StubHttpMessageHandler(new HttpResponseMessage
        {
            StatusCode = HttpStatusCode.OK,
            Content = new StringContent(scheduleJson(reportId))
        });
        typeof(FacilityController).GetField("_httpClient", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.SetValue(_controller, new StubHttpClientFactory(new HttpClient(handler)));

        return (facilityId, reportId);
    }

    private class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage _response;

        public StubHttpMessageHandler(HttpResponseMessage response)
        {
            _response = response;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_response);
        }
    }

    // Never answers: the request ends only when the token it was sent with is cancelled.
    private class WaitingHttpMessageHandler : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    private class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public StubHttpClientFactory(HttpClient client)
        {
            _client = client;
        }

        public HttpClient CreateClient(string name)
        {
            return _client;
        }
    }
}

class NoOpQuartzLogProvider : Quartz.Logging.ILogProvider
{
    public Quartz.Logging.Logger GetLogger(string name) => (level, func, exception, parameters) => true;
    public IDisposable OpenNestedContext(string message) => NoOpDisposable.Instance;
    public IDisposable OpenMappedContext(string key, object value, bool destructure = false) => NoOpDisposable.Instance;

    private class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}