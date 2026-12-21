using System.Security.Claims;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Controllers;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Moq;
using Claim = System.Security.Claims.Claim;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers the retention endpoints: the answer to each outcome of a request, who is recorded as having asked,
/// and the reads' input handling.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionRunControllerTests
{
    private static readonly RetentionRunRequest Run = new()
    {
        RunId = Guid.NewGuid(),
        Window = new RetentionWindow { Unit = RetentionWindowUnit.Months, Count = 3 },
        CutoffDateTime = new DateTimeOffset(2026, 9, 18, 0, 0, 0, TimeSpan.Zero),
        InitiatedBy = RetentionInitiatedBy.Manual,
        InitiatedByUserId = "user-1",
        InitiatedByUserName = "Pat Admin"
    };

    private readonly Mock<IManualRetentionRun> _manualRun = new();
    private readonly Mock<IRetentionRunQuery> _query = new();

    public RetentionRunControllerTests()
    {
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.Started,
            Run = Run,
            Outcome = new RetentionRunOutcome(2, 30, 1)
        });
    }

    [Theory]
    [InlineData(typeof(RetentionRunController))]
    [InlineData(typeof(RetentionSettingsController))]
    public void Controller_Always_RequiresALinkAdministrator(Type controller)
    {
        var authorize = Assert.Single(controller.GetCustomAttributes(typeof(AuthorizeAttribute), false));

        Assert.Equal(PolicyNames.IsLinkAdmin, ((AuthorizeAttribute)authorize).Policy);
    }

    [Fact]
    public async Task Create_Started_ReturnsCreatedWithTheRunsLocation()
    {
        var result = await CreateController().Create(new RetentionRunRequestModel { Window = "P3M" },
                                                     CancellationToken.None);

        var created = Assert.IsType<CreatedResult>(result);
        Assert.Equal($"/api/report/retention-runs/{Run.RunId}", created.Location);
        var model = Assert.IsType<RetentionRunStartedModel>(created.Value);
        Assert.Equal(Run.RunId, model.RunId);
        Assert.Equal("P3M", model.Window);
        Assert.Equal(2, model.CleanupCount);
        Assert.Equal(30, model.ReportCount);
        Assert.Equal(1, model.SkippedReportCount);
    }

    [Fact]
    public async Task Create_NothingEligible_ReturnsOkWithoutARunId()
    {
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.NothingEligible,
            Run = Run,
            Outcome = new RetentionRunOutcome(0, 0, 0)
        });

        var result = await CreateController().Create(null, CancellationToken.None);

        var model = Assert.IsType<RetentionRunStartedModel>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Null(model.RunId);
        Assert.Equal(0, model.CleanupCount);
        Assert.Equal(0, model.ReportCount);
    }

    [Fact]
    public async Task Create_NoBodyOrWindow_AsksForTheConfiguredWindow()
    {
        await CreateController().Create(null, CancellationToken.None);
        await CreateController().Create(new RetentionRunRequestModel(), CancellationToken.None);

        _manualRun.Verify(m => m.RequestAsync(null,
                                              It.IsAny<string>(),
                                              It.IsAny<string>(),
                                              It.IsAny<CancellationToken>()),
                          Times.Exactly(2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("3 months")]
    [InlineData("P0D")]
    [InlineData("P4Y")]
    public async Task Create_InvalidWindow_ReturnsBadRequestAndStartsNothing(string window)
    {
        var result = await CreateController().Create(new RetentionRunRequestModel { Window = window },
                                                     CancellationToken.None);

        var problem = AssertProblem(result, StatusCodes.Status400BadRequest);
        Assert.StartsWith("The window ", problem.Detail);
        _manualRun.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_AnotherRunIsActive_ReturnsConflictNamingIt()
    {
        var active = new ActiveRetentionRun(Guid.NewGuid(), new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.Refused,
            ActiveRun = active
        });

        var result = await CreateController().Create(null, CancellationToken.None);

        var problem = AssertProblem(result, StatusCodes.Status409Conflict);
        Assert.Contains(active.RunId.ToString(), problem.Detail);
        Assert.Equal(active.RunId, problem.Extensions["activeRunId"]);
        Assert.Equal(active.StartedDateTime, problem.Extensions["activeRunStartedDateTime"]);
    }

    [Fact]
    public async Task Create_AnotherRunIsBeingStarted_ReturnsConflict()
    {
        SetupResult(new ManualRetentionRunResult { Status = ManualRetentionRunStatus.Refused });

        var result = await CreateController().Create(null, CancellationToken.None);

        var problem = AssertProblem(result, StatusCodes.Status409Conflict);
        Assert.Contains("is being started", problem.Detail);
        Assert.False(problem.Extensions.ContainsKey("activeRunId"));
    }

    [Fact]
    public async Task Create_Failed_ReturnsServerErrorWithTheReason()
    {
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.Failed,
            FailureReason = "Retention:Participants is invalid."
        });

        var result = await CreateController().Create(null, CancellationToken.None);

        var problem = AssertProblem(result, StatusCodes.Status500InternalServerError);
        Assert.Contains("Retention:Participants is invalid.", problem.Detail);
    }

    [Fact]
    public async Task Create_TokenWithAName_RecordsTheIdAndTheName()
    {
        await CreateController(("sub", "user-1"), ("name", "Pat Admin"), ("email", "pat@example.org"))
            .Create(null, CancellationToken.None);

        VerifyUser("user-1", "Pat Admin");
    }

    [Fact]
    public async Task Create_TokenWithGivenAndFamilyNames_RecordsBoth()
    {
        await CreateController(("sub", "user-1"), ("given_name", "Pat"), ("family_name", "Admin"))
            .Create(null, CancellationToken.None);

        VerifyUser("user-1", "Pat Admin");
    }

    [Fact]
    public async Task Create_TokenWithoutAName_RecordsTheEmail()
    {
        await CreateController(("sub", "user-1"), ("name", " "), ("email", "pat@example.org"))
            .Create(null, CancellationToken.None);

        VerifyUser("user-1", "pat@example.org");
    }

    [Fact]
    public async Task Create_TokenWithNoUser_RecordsUnknown()
    {
        await CreateController().Create(null, CancellationToken.None);

        VerifyUser("Unknown", "Unknown");
    }

    [Fact]
    public async Task Create_ClaimsLongerThanTheColumns_AreCut()
    {
        await CreateController(("sub", new string('a', 150)), ("name", new string('b', 300)))
            .Create(null, CancellationToken.None);

        VerifyUser(new string('a', 100), new string('b', 256));
    }

    [Theory]
    [InlineData(0, 0, 10, 1)]
    [InlineData(101, -1, 10, 1)]
    [InlineData(100, 3, 100, 3)]
    public async Task Search_PagingOutOfRange_FallsBackToTheDefaults(int pageSize,
                                                                     int pageNumber,
                                                                     int expectedSize,
                                                                     int expectedNumber)
    {
        var page = new PagedConfigModel<RetentionRunModel>([], new PaginationMetadata(expectedSize, expectedNumber, 0));
        _query
            .Setup(q => q.SearchAsync(expectedSize, expectedNumber, It.IsAny<CancellationToken>()))
            .ReturnsAsync(page);

        var result = await CreateController().Search(pageSize, pageNumber, CancellationToken.None);

        Assert.Same(page, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task GetById_NotAGuid_ReturnsBadRequest()
    {
        var result = await CreateController().GetById("not-an-id", CancellationToken.None);

        Assert.Equal("Invalid Id format", AssertProblem(result.Result, StatusCodes.Status400BadRequest).Detail);
    }

    [Fact]
    public async Task GetById_KnownRun_ReturnsIt()
    {
        var run = new RetentionRunDetailModel
        {
            RunId = Guid.NewGuid(),
            InitiatedBy = RetentionInitiatedBy.Manual,
            InitiatedByUserName = "Pat Admin",
            CutoffDateTime = DateTimeOffset.UnixEpoch,
            Status = RetentionCleanupStatus.InProgress,
            IsActive = true,
            StartedDateTime = DateTimeOffset.UnixEpoch,
            ReportCount = 1,
            Cleanups = []
        };
        _query.Setup(q => q.FindAsync(run.RunId, It.IsAny<CancellationToken>())).ReturnsAsync(run);

        var result = await CreateController().GetById(run.RunId.ToString(), CancellationToken.None);

        Assert.Same(run, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task GetById_UnknownRun_ReturnsNotFound()
    {
        var result = await CreateController().GetById(Guid.NewGuid().ToString(), CancellationToken.None);

        AssertProblem(result.Result, StatusCodes.Status404NotFound);
    }

    [Theory]
    [InlineData(null, "P3M")]
    [InlineData("P1Y", "P12M")]
    [InlineData("P4Y", null)]
    public void GetSettings_Configured_ReturnsTheWindowUnlessInvalid(string? configured, string? expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Retention:Window"] = configured })
            .Build();

        var result = new RetentionSettingsController(RetentionCheckSettings.FromConfiguration(configuration)).Get();

        Assert.Equal(new RetentionSettingsModel(expected, 36, 1095),
                     Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    private static ProblemDetails AssertProblem(IActionResult? result, int statusCode)
    {
        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(statusCode, objectResult.StatusCode);

        return Assert.IsType<ProblemDetails>(objectResult.Value);
    }

    private void SetupResult(ManualRetentionRunResult result)
    {
        _manualRun
            .Setup(m => m.RequestAsync(It.IsAny<RetentionWindow?>(),
                                       It.IsAny<string>(),
                                       It.IsAny<string>(),
                                       It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
    }

    private void VerifyUser(string userId, string userName)
    {
        _manualRun.Verify(m => m.RequestAsync(It.IsAny<RetentionWindow?>(),
                                              userId,
                                              userName,
                                              It.IsAny<CancellationToken>()),
                          Times.Once);
    }

    private RetentionRunController CreateController(params (string Type, string Value)[] claims)
    {
        var identity = new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "TestBearer");

        return new RetentionRunController(_manualRun.Object, _query.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }
}
