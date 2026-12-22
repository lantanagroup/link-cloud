using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.DataAcquisition.Controllers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Http;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Moq.AutoMock;
using System.Net;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.DataAcquisition.Controllers;

[Trait("Category", "UnitTests")]
public class EncounterMappingControllerTests
{
    private const string FacilityId = "test-facility-id";
    private const string EncounterId = "test-encounter-id";
    private const string PatientId = "test-patient-id";

    // Real MVC services so CreateAsync's TryValidateModel/ValidationProblem run against the
    // actual DataAnnotations validator and ProblemDetailsFactory instead of throwing NRE.
    private static readonly IServiceProvider MvcServices = BuildMvcServices();

    private static IServiceProvider BuildMvcServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Builds a controller wired for the POST path: ControllerContext (for CreatedAtAction URL
    /// generation), ObjectValidator (for TryValidateModel) and ProblemDetailsFactory (for ValidationProblem).
    /// </summary>
    private static EncounterMappingController CreatePostController(AutoMocker mocker)
    {
        var controller = mocker.CreateInstance<EncounterMappingController>();
        controller.ControllerContext = new ControllerContext
        {
            ActionDescriptor = new ControllerActionDescriptor(),
            HttpContext = new DefaultHttpContext { RequestServices = MvcServices }
        };
        controller.ObjectValidator = MvcServices.GetRequiredService<IObjectModelValidator>();
        controller.ProblemDetailsFactory = MvcServices.GetRequiredService<ProblemDetailsFactory>();
        return controller;
    }

    private static WebApplication BuildTestApp(IEncounterMappingManager manager, IEncounterMappingQueries queries)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["Authentication:EnableAnonymousAccess"] = "true";
        builder.Services.AddSingleton(manager);
        builder.Services.AddSingleton(queries);
        builder.Services.AddApiProblemDetails();
        builder.Services.AddControllers(options => options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true)
            .AddApplicationPart(typeof(EncounterMappingController).Assembly);
        builder.Services.AddAuthorization(options =>
            options.AddPolicy(PolicyNames.IsLinkAdmin, policy => policy.RequireAssertion(_ => true)));

        var app = builder.Build();
        app.UseApiProblemDetails();
        app.MapControllers();
        return app;
    }

    [Theory]
    [InlineData("POST", """{"patientId":"p","encounterId":"e"}""", "Facility ID is required.")]
    [InlineData("POST", """{"facilityId":"f","encounterId":"e"}""", "Patient ID is required.")]
    [InlineData("POST", """{"facilityId":"f","patientId":"p"}""", "Encounter ID is required.")]
    [InlineData("PUT", """{"mappedToOrg":blah}""", "Invalid value for 'mappedToOrg'. Expected a boolean.")]
    [InlineData("PUT", """{"mappedToOrg":"blah"}""", "Invalid value for 'mappedToOrg'. Expected a boolean.")]
    public async Task InvalidBody_ReturnsConciseProblemBeforeBusinessLogic(string method, string json, string detail)
    {
        var manager = new Mock<IEncounterMappingManager>();
        await using var app = BuildTestApp(manager.Object, Mock.Of<IEncounterMappingQueries>());
        await app.StartAsync();
        using var client = app.GetTestClient();
        var route = "/api/data-acquisition/encounter-mappings" + (method == "PUT" ? "/1" : "");
        using var request = new HttpRequestMessage(new HttpMethod(method), route)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(detail, problem!.Detail);
        Assert.DoesNotContain("errors", problem.Extensions.Keys);
        manager.VerifyNoOtherCalls();
    }

    #region GET /encounter-mappings/{id}

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsOk()
    {
        var mocker = new AutoMocker();
        var model = new EncounterMappingModel { EncounterMappingId = 1, FacilityId = FacilityId, EncounterId = EncounterId };
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByIdAsync(1))
            .ReturnsAsync(model);

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByIdAsync(1);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(model, ok.Value);
    }

    [Fact]
    public async Task GetByIdAsync_NonExistingId_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByIdAsync(It.IsAny<int>()))
            .ReturnsAsync((EncounterMappingModel?)null);

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByIdAsync(int.MaxValue);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.NotFound, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetByIdAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByIdAsync(It.IsAny<int>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByIdAsync(1);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    #endregion

    #region GET /encounter-mappings/facilities/{facilityId}

    [Fact]
    public async Task GetByFacilityIdAsync_ExistingFacility_ReturnsOkWithList()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAsync(It.IsAny<string>()))
            .ReturnsAsync(new List<EncounterMappingModel>
            {
                new() { EncounterMappingId = 1, FacilityId = FacilityId, EncounterId = EncounterId }
            });

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAsync(FacilityId);

        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<List<EncounterMappingModel>>(ok.Value);
        Assert.Single(list);
    }

    [Fact]
    public async Task GetByFacilityIdAsync_EmptyFacilityId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAsync(string.Empty);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetByFacilityIdAsync_NonExistingFacility_ReturnsOkWithEmptyList()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAsync(It.IsAny<string>()))
            .ReturnsAsync(new List<EncounterMappingModel>());

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAsync("NonExisting");

        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<List<EncounterMappingModel>>(ok.Value);
        Assert.Empty(list);
    }

    [Fact]
    public async Task GetByFacilityIdAndPatientIdAsync_NoMatch_ReturnsOkWithEmptyList()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAndPatientIdAsync(FacilityId, PatientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EncounterMappingModel>());

        var result = await mocker.CreateInstance<EncounterMappingController>()
            .GetByFacilityIdAndPatientIdAsync(FacilityId, PatientId);

        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<List<EncounterMappingModel>>(ok.Value);
        Assert.Empty(list);
    }

    [Fact]
    public async Task GetByFacilityIdAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAsync(It.IsAny<string>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAsync(FacilityId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    #endregion

    #region GET /encounter-mappings/facilities/{facilityId}/encounters/{encounterId}

    [Fact]
    public async Task GetByFacilityIdAndEncounterIdAsync_ExistingRecord_ReturnsOk()
    {
        var mocker = new AutoMocker();
        var model = new EncounterMappingModel { EncounterMappingId = 1, FacilityId = FacilityId, EncounterId = EncounterId };
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAndEncounterIdAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(model);

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndEncounterIdAsync(FacilityId, EncounterId);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(model, ok.Value);
    }

    [Fact]
    public async Task GetByFacilityIdAndEncounterIdAsync_NotFound_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAndEncounterIdAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((EncounterMappingModel?)null);

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndEncounterIdAsync(FacilityId, EncounterId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.NotFound, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetByFacilityIdAndEncounterIdAsync_EmptyFacilityId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndEncounterIdAsync(string.Empty, EncounterId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetByFacilityIdAndEncounterIdAsync_EmptyEncounterId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndEncounterIdAsync(FacilityId, string.Empty);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetByFacilityIdAndEncounterIdAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAndEncounterIdAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndEncounterIdAsync(FacilityId, EncounterId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    #endregion

    #region GET /encounter-mappings/facilities/{facilityId}/patients/{patientId}

    [Fact]
    public async Task GetByFacilityIdAndPatientIdAsync_ExistingRecords_ReturnsOkWithList()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAndPatientIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EncounterMappingModel>
            {
                new() { EncounterMappingId = 1, FacilityId = FacilityId, PatientId = PatientId }
            });

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndPatientIdAsync(FacilityId, PatientId);

        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<List<EncounterMappingModel>>(ok.Value);
        Assert.Single(list);
    }

    [Fact]
    public async Task GetByFacilityIdAndPatientIdAsync_EmptyFacilityId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndPatientIdAsync(string.Empty, PatientId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetByFacilityIdAndPatientIdAsync_EmptyPatientId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndPatientIdAsync(FacilityId, string.Empty);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task GetByFacilityIdAndPatientIdAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.GetByFacilityIdAndPatientIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.GetByFacilityIdAndPatientIdAsync(FacilityId, PatientId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    #endregion

    #region GET /encounter-mappings/facilities/{facilityId}/search

    [Theory]
    [InlineData("patientId=")]
    [InlineData("patientId=%20%20")]
    [InlineData("patientId=a!b")]
    [InlineData("encounterId=")]
    [InlineData("encounterId=%20%20")]
    [InlineData("encounterId=a!b")]
    public async Task SearchAsync_BlankOrChangedFilter_ReturnsHttp400(string query)
    {
        var queries = new Mock<IEncounterMappingQueries>();
        await using var app = BuildTestApp(Mock.Of<IEncounterMappingManager>(), queries.Object);
        await app.StartAsync();
        using var client = app.GetTestClient();

        using var response = await client.GetAsync($"/api/data-acquisition/encounter-mappings/facilities/{FacilityId}/search?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        queries.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SearchAsync_ChangedFacilityId_ReturnsBadRequestWithoutQuerying()
    {
        var mocker = new AutoMocker();
        var result = await mocker.CreateInstance<EncounterMappingController>()
            .SearchAsync("a!b", new EncounterMappingSearchParameters());

        Assert.Equal(400, Assert.IsType<ObjectResult>(result).StatusCode);
        mocker.GetMock<IEncounterMappingQueries>().VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(int.MaxValue, 100)]
    public async Task SearchAsync_PositivePageSize_UsesCappedSizeForQueryAndMetadata(int requestedSize, int expectedSize)
    {
        const int pageNumber = 3;
        var mocker = new AutoMocker();
        var paged = new PagedConfigModel<EncounterMappingModel>(
            new List<EncounterMappingModel> { new() { EncounterMappingId = 1, FacilityId = FacilityId } },
            new PaginationMetadata(expectedSize, pageNumber, 201));
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.SearchAsync(It.IsAny<EncounterMappingSearchModel>(), pageNumber, expectedSize,
                null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(paged);

        var controller = mocker.CreateInstance<EncounterMappingController>();
        var result = await controller.SearchAsync(FacilityId, new EncounterMappingSearchParameters(), pageNumber, requestedSize);

        var ok = Assert.IsType<OkObjectResult>(result);
        var actual = Assert.IsAssignableFrom<PagedConfigModel<EncounterMappingModel>>(ok.Value);
        Assert.Single(actual.Records);
        Assert.Equal(expectedSize, actual.Metadata.PageSize);
    }

    [Theory]
    [InlineData("!!!", null, "patientId")]
    [InlineData(null, "!!!", "encounterId")]
    [InlineData("! !", EncounterId, "patientId")]
    [InlineData(PatientId, "! !", "encounterId")]
    public async Task SearchAsync_FilterSanitizedToBlank_ReturnsBadRequestWithoutQuerying(
        string? patientId, string? encounterId, string invalidField)
    {
        var mocker = new AutoMocker();
        var filters = new EncounterMappingSearchParameters { PatientId = patientId, EncounterId = encounterId };

        var result = await mocker.CreateInstance<EncounterMappingController>().SearchAsync(FacilityId, filters);

        var error = Assert.IsType<ObjectResult>(result);
        Assert.Equal(400, error.StatusCode);
        Assert.Contains(invalidField, Assert.IsType<ProblemDetails>(error.Value).Detail);
        mocker.GetMock<IEncounterMappingQueries>().VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(PatientId, null)]
    [InlineData(null, EncounterId)]
    [InlineData(PatientId, EncounterId)]
    public async Task SearchAsync_ValidAndOmittedFilters_PreservesQueryScope(string? patientId, string? encounterId)
    {
        var mocker = new AutoMocker();
        var filters = new EncounterMappingSearchParameters { PatientId = patientId, EncounterId = encounterId };
        var queries = mocker.GetMock<IEncounterMappingQueries>();
        queries.Setup(q => q.SearchAsync(It.IsAny<EncounterMappingSearchModel>(), 1, 10, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedConfigModel<EncounterMappingModel>([], new PaginationMetadata(10, 1, 0)));

        var result = await mocker.CreateInstance<EncounterMappingController>().SearchAsync(FacilityId, filters);

        Assert.IsType<OkObjectResult>(result);
        queries.Verify(q => q.SearchAsync(It.Is<EncounterMappingSearchModel>(s =>
            s.FacilityId == FacilityId && s.PatientId == patientId && s.EncounterId == encounterId),
            1, 10, null, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    [InlineData(int.MaxValue, 10)]
    public async Task SearchAsync_InvalidPaging_ReturnsBadRequest(int page, int size)
    {
        var mocker = new AutoMocker();
        var result = await mocker.CreateInstance<EncounterMappingController>()
            .SearchAsync(FacilityId, new EncounterMappingSearchParameters(), page, size);

        Assert.Equal(400, Assert.IsType<ObjectResult>(result).StatusCode);
        mocker.GetMock<IEncounterMappingQueries>().VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 11)]
    public async Task SearchAsync_NoResults_ReturnsOkWithEmptyPagedResult(int page, int count)
    {
        var mocker = new AutoMocker();
        var paged = new PagedConfigModel<EncounterMappingModel>(
            new List<EncounterMappingModel>(),
            new PaginationMetadata(10, page, count));
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.SearchAsync(It.IsAny<EncounterMappingSearchModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<SortOrder?>()))
            .ReturnsAsync(paged);

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.SearchAsync(FacilityId, new EncounterMappingSearchParameters(), page);

        // Empty results still return 200 with valid paging metadata so the UI can render its empty state.
        var ok = Assert.IsType<OkObjectResult>(result);
        var actual = Assert.IsAssignableFrom<PagedConfigModel<EncounterMappingModel>>(ok.Value);
        Assert.Empty(actual.Records);
        Assert.Equal(page, actual.Metadata.PageNumber);
        Assert.Equal(count, actual.Metadata.TotalCount);
    }

    [Fact]
    public async Task SearchAsync_InvalidSortBy_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.SearchAsync(FacilityId, new EncounterMappingSearchParameters(), sortBy: "LocationId");

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Theory]
    [InlineData("EncounterId")]
    [InlineData("patientid")]
    public async Task SearchAsync_ValidSortBy_PassesSortThroughToQueries(string sortBy)
    {
        var mocker = new AutoMocker();
        var paged = new PagedConfigModel<EncounterMappingModel>(
            new List<EncounterMappingModel>(),
            new PaginationMetadata(10, 1, 0));
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.SearchAsync(It.IsAny<EncounterMappingSearchModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<SortOrder?>()))
            .ReturnsAsync(paged);

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.SearchAsync(FacilityId, new EncounterMappingSearchParameters(), sortBy: sortBy, sortOrder: SortOrder.Ascending);

        Assert.IsType<OkObjectResult>(result);
        mocker.GetMock<IEncounterMappingQueries>().Verify(
            q => q.SearchAsync(It.IsAny<EncounterMappingSearchModel>(), It.IsAny<int>(), It.IsAny<int>(), sortBy, SortOrder.Ascending),
            Times.Once);
    }

    [Fact]
    public async Task SearchAsync_EmptyFacilityId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.SearchAsync(string.Empty, new EncounterMappingSearchParameters());

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task SearchAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingQueries>()
            .Setup(q => q.SearchAsync(It.IsAny<EncounterMappingSearchModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<SortOrder?>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.SearchAsync(FacilityId, new EncounterMappingSearchParameters());

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    #endregion

    #region PUT /encounter-mappings/{id}

    [Fact]
    public async Task UpdateByIdAsync_ExistingId_ReturnsAccepted()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.UpdateByIdAsync(It.IsAny<int>(), It.IsAny<UpdateEncounterMappingModel>()))
            .ReturnsAsync(new EncounterMappingModel { EncounterMappingId = 1 });

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByIdAsync(1, new UpdateEncounterMappingApiModel { MappedToOrg = true });

        Assert.IsType<AcceptedResult>(result);
    }

    [Fact]
    public async Task UpdateByIdAsync_NullModel_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByIdAsync(1, null!);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task UpdateByIdAsync_NonExistingId_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.UpdateByIdAsync(It.IsAny<int>(), It.IsAny<UpdateEncounterMappingModel>()))
            .ThrowsAsync(new KeyNotFoundException("EncounterMapping with id 9999 not found."));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByIdAsync(int.MaxValue, new UpdateEncounterMappingApiModel { MappedToOrg = false });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.NotFound, objectResult.StatusCode);
    }

    [Fact]
    public async Task UpdateByIdAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.UpdateByIdAsync(It.IsAny<int>(), It.IsAny<UpdateEncounterMappingModel>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByIdAsync(1, new UpdateEncounterMappingApiModel { MappedToOrg = true });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    #endregion

    #region PUT /encounter-mappings/facilities/{facilityId}/encounters/{encounterId}

    [Fact]
    public async Task UpdateByFacilityIdAndEncounterIdAsync_ValidInput_ReturnsAccepted()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.UpdateByFacilityIdAndEncounterIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UpdateEncounterMappingModel>()))
            .ReturnsAsync(new EncounterMappingModel { EncounterMappingId = 1 });

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByFacilityIdAndEncounterIdAsync(FacilityId, EncounterId, new UpdateEncounterMappingApiModel { MappedToOrg = true });

        Assert.IsType<AcceptedResult>(result);
    }

    [Fact]
    public async Task UpdateByFacilityIdAndEncounterIdAsync_EmptyFacilityId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByFacilityIdAndEncounterIdAsync(string.Empty, EncounterId, new UpdateEncounterMappingApiModel { MappedToOrg = true });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task UpdateByFacilityIdAndEncounterIdAsync_EmptyEncounterId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByFacilityIdAndEncounterIdAsync(FacilityId, string.Empty, new UpdateEncounterMappingApiModel { MappedToOrg = true });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task UpdateByFacilityIdAndEncounterIdAsync_NullModel_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByFacilityIdAndEncounterIdAsync(FacilityId, EncounterId, null!);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Fact]
    public async Task UpdateByFacilityIdAndEncounterIdAsync_NonExistingRecord_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.UpdateByFacilityIdAndEncounterIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UpdateEncounterMappingModel>()))
            .ThrowsAsync(new KeyNotFoundException("EncounterMapping not found."));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByFacilityIdAndEncounterIdAsync(FacilityId, EncounterId, new UpdateEncounterMappingApiModel { MappedToOrg = false });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.NotFound, objectResult.StatusCode);
    }

    [Fact]
    public async Task UpdateByFacilityIdAndEncounterIdAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.UpdateByFacilityIdAndEncounterIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UpdateEncounterMappingModel>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.UpdateByFacilityIdAndEncounterIdAsync(FacilityId, EncounterId, new UpdateEncounterMappingApiModel { MappedToOrg = true });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    #endregion

    #region POST /encounter-mappings

    [Fact]
    public async Task CreateAsync_ValidModel_ReturnsCreated()
    {
        var mocker = new AutoMocker();
        var created = new EncounterMappingModel { EncounterMappingId = 42, FacilityId = FacilityId, EncounterId = EncounterId, PatientId = PatientId };
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.CreateAsync(It.IsAny<CreateEncounterMappingModel>()))
            .ReturnsAsync(created);

        var controller = CreatePostController(mocker);

        var result = await controller.CreateAsync(new CreateEncounterMappingModel
        {
            FacilityId = FacilityId,
            EncounterId = EncounterId,
            PatientId = PatientId
        });

        var createdAt = Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(nameof(EncounterMappingController.GetByIdAsync), createdAt.ActionName);
        Assert.Equal(42, createdAt.RouteValues!["id"]);
        Assert.Same(created, createdAt.Value);
    }

    [Fact]
    public async Task CreateAsync_NullModel_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.CreateAsync(null!);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
    }

    [Theory]
    [InlineData("", EncounterId, PatientId)]   // FacilityId sanitizes to empty
    [InlineData(FacilityId, "", PatientId)]    // EncounterId sanitizes to empty
    [InlineData(FacilityId, EncounterId, "")]  // PatientId sanitizes to empty
    public async Task CreateAsync_RequiredFieldEmptyAfterSanitization_ReturnsValidationProblem(
        string facilityId, string encounterId, string patientId)
    {
        var mocker = new AutoMocker();
        var controller = CreatePostController(mocker);

        // "!!!" survives HTML sanitization but the [^a-zA-Z0-9-_. ] removal in SanitizeAndRemove
        // strips it to an empty string, so the [Required(AllowEmptyStrings = false)] re-validation should reject it.
        var result = await controller.CreateAsync(new CreateEncounterMappingModel
        {
            FacilityId = string.IsNullOrEmpty(facilityId) ? "!!!" : facilityId,
            EncounterId = string.IsNullOrEmpty(encounterId) ? "!!!" : encounterId,
            PatientId = string.IsNullOrEmpty(patientId) ? "!!!" : patientId
        });

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
        Assert.IsAssignableFrom<ValidationProblemDetails>(objectResult.Value);

        // The manager must never be invoked when post-sanitization validation fails.
        mocker.GetMock<IEncounterMappingManager>()
            .Verify(m => m.CreateAsync(It.IsAny<CreateEncounterMappingModel>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_SanitizesFieldsBeforeCreating()
    {
        var mocker = new AutoMocker();
        CreateEncounterMappingModel? captured = null;
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.CreateAsync(It.IsAny<CreateEncounterMappingModel>()))
            .Callback<CreateEncounterMappingModel, CancellationToken>((m, _) => captured = m)
            .ReturnsAsync(new EncounterMappingModel { EncounterMappingId = 1 });

        var controller = CreatePostController(mocker);

        var result = await controller.CreateAsync(new CreateEncounterMappingModel
        {
            // Trailing disallowed characters are stripped; the alphanumeric/-_. remainder survives.
            FacilityId = "facility-1!!!",
            EncounterId = "encounter-1@@@",
            PatientId = "patient-1###"
        });

        Assert.IsType<CreatedAtActionResult>(result);
        Assert.NotNull(captured);
        Assert.Equal("facility-1", captured!.FacilityId);
        Assert.Equal("encounter-1", captured.EncounterId);
        Assert.Equal("patient-1", captured.PatientId);
    }

    [Fact]
    public async Task CreateAsync_GenericException_ReturnsInternalServerError()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.CreateAsync(It.IsAny<CreateEncounterMappingModel>()))
            .ThrowsAsync(new Exception("boom"));

        var controller = CreatePostController(mocker);

        var result = await controller.CreateAsync(new CreateEncounterMappingModel
        {
            FacilityId = FacilityId,
            EncounterId = EncounterId,
            PatientId = PatientId
        });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.InternalServerError, objectResult.StatusCode);
    }

    [Fact]
    public async Task CreateAsync_FacilityOrPatientNotFound_ReturnsNotFound()
    {
        // The manager rejects an invalid facility or a patient not associated with the facility
        // by throwing NotFoundException, which the controller maps to 404.
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.CreateAsync(It.IsAny<CreateEncounterMappingModel>()))
            .ThrowsAsync(new NotFoundException("PatientId patient-46869 is not associated with FacilityId 10566."));

        var controller = CreatePostController(mocker);

        var result = await controller.CreateAsync(new CreateEncounterMappingModel
        {
            FacilityId = FacilityId,
            EncounterId = EncounterId,
            PatientId = PatientId
        });

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.NotFound, objectResult.StatusCode);
    }

    [Fact]
    public async Task CreateAsync_MappingAlreadyExists_ReturnsConflict()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.CreateAsync(It.IsAny<CreateEncounterMappingModel>()))
            .ThrowsAsync(new EntityAlreadyExistsException());

        var controller = CreatePostController(mocker);

        var result = await controller.CreateAsync(new CreateEncounterMappingModel
        {
            FacilityId = FacilityId,
            EncounterId = EncounterId,
            PatientId = PatientId
        });

        var objectResult = Assert.IsType<ObjectResult>(result);
        var problemDetails = Assert.IsType<ProblemDetails>(objectResult.Value);

        Assert.Equal((int)HttpStatusCode.Conflict, objectResult.StatusCode);
        Assert.Equal("The request could not be completed because it conflicts with the current state of the resource.",
            problemDetails.Detail);
    }

    #endregion

    #region DELETE /encounter-mappings/facilities/{facilityId}

    [Fact]
    public async Task DeleteByFacilityIdAsync_DeletesOnlyThatFacility()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        using var cancellation = new CancellationTokenSource();
        var result = await controller.DeleteByFacilityIdAsync(FacilityId, cancellation.Token);

        var accepted = Assert.IsType<AcceptedResult>(result);
        Assert.Equal((int)HttpStatusCode.Accepted, accepted.StatusCode);
        mocker.GetMock<IEncounterMappingManager>().Verify(
            m => m.DeleteByFacilityIdAsync(FacilityId, cancellation.Token),
            Times.Once);
        mocker.GetMock<IEncounterMappingManager>().Verify(
            m => m.DeleteByFacilityIdAsync(It.Is<string>(id => id != FacilityId), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task DeleteByFacilityIdAsync_EmptyFacilityId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.DeleteByFacilityIdAsync("  ", CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal((int)HttpStatusCode.BadRequest, objectResult.StatusCode);
        mocker.GetMock<IEncounterMappingManager>().Verify(
            m => m.DeleteByFacilityIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task DeleteByFacilityIdAsync_MissingFacility_IsANoOp()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IEncounterMappingManager>()
            .Setup(m => m.DeleteByFacilityIdAsync("missing-facility", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var controller = mocker.CreateInstance<EncounterMappingController>();

        var result = await controller.DeleteByFacilityIdAsync("missing-facility", CancellationToken.None);

        Assert.IsType<AcceptedResult>(result);
        mocker.GetMock<IEncounterMappingManager>().Verify(
            m => m.DeleteByFacilityIdAsync("missing-facility", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    #endregion
}
