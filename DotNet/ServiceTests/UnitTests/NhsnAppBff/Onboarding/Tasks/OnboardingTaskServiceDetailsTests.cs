using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class OnboardingTaskServiceDetailsTests
{
    private const string DraftJson = """{"fhirServerBaseUrl":"https://draft"}""";
    private const string LinkJson = """{"timeZone":"America/New_York"}""";
    private const string FacilityValuesJson = """{"timeZone":"America/New_York","vendor":"Epic"}""";

    private readonly DbContextOptions<NhsnAppDbContext> _options = new DbContextOptionsBuilder<NhsnAppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options;

    private readonly Mock<INhsnUserContext> _userContext = new();
    private readonly Mock<IFacilityWriteLock> _writeLock = new();
    private readonly Mock<IFacilityAdministrationService> _administration = new();
    private readonly Mock<IOnboardingTaskHandler> _facility = Handler(OnboardingTaskKey.Facility);
    private readonly Mock<IOnboardingTaskHandler> _server = Handler(OnboardingTaskKey.Server);
    private readonly Mock<IOnboardingTaskHandler> _hsloc = Handler(OnboardingTaskKey.Hsloc);

    public OnboardingTaskServiceDetailsTests()
    {
        _userContext.Setup(u => u.RequireFacilityId()).Returns(TaskRows.FacilityId);
        _facility.Setup(h => h.ReadFromLinkAsync(TaskRows.FacilityId, It.IsAny<OnboardingTaskWorkflow>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Evaluation(LinkJson));
        _server.Setup(h => h.EvaluateDraft(DraftJson)).Returns(Evaluation(DraftJson));
    }

    [Fact]
    public async Task GetTaskDetails_ReturnsEachAvailableAutoSavedTask_FromItsDraftOrFromLink()
    {
        await SeedAsync(TaskRows.Complete(OnboardingTaskKey.Facility), TaskRows.InProgress(OnboardingTaskKey.Server, draftJson: DraftJson));

        var response = await CreateService().GetTaskDetailsAsync();

        response.Tasks.Select(t => t.Key).Should().Equal(OnboardingTaskKey.Facility, OnboardingTaskKey.Server);
        response.Tasks[0].Status.Should().Be(TaskDisplayStatus.Complete);
        response.Tasks[0].Values!.Value.GetRawText().Should().Be(FacilityValuesJson);
        response.Tasks[1].Status.Should().Be(TaskDisplayStatus.InProgress);
        response.Tasks[1].Values!.Value.GetRawText().Should().Be(DraftJson);
        _hsloc.Verify(h => h.ReadFromLinkAsync(It.IsAny<string>(), It.IsAny<OnboardingTaskWorkflow>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetTaskDetails_MatchesGetTask_ForTheSameTask()
    {
        await SeedAsync(TaskRows.Complete(OnboardingTaskKey.Facility), TaskRows.InProgress(OnboardingTaskKey.Server, draftJson: DraftJson));
        var service = CreateService();

        var batch = (await service.GetTaskDetailsAsync()).Tasks.Single(t => t.Key == OnboardingTaskKey.Server);
        var single = await service.GetTaskAsync(OnboardingTaskKey.Server);

        batch.Should().BeEquivalentTo(single, options => options.Excluding(d => d.Values));
        batch.Values!.Value.GetRawText().Should().Be(single.Values!.Value.GetRawText());
    }

    [Fact]
    public async Task GetTaskDetails_LinkFailureOnOneTask_LeavesOnlyThatTasksValuesEmpty()
    {
        await SeedAsync(TaskRows.Complete(OnboardingTaskKey.Facility), TaskRows.InProgress(OnboardingTaskKey.Server, draftJson: DraftJson));
        _facility.Setup(h => h.ReadFromLinkAsync(TaskRows.FacilityId, It.IsAny<OnboardingTaskWorkflow>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new LinkServiceException("Tenant", "GetFacility", 503, null, null));

        var response = await CreateService().GetTaskDetailsAsync();

        response.Tasks.Select(t => t.Key).Should().Equal(OnboardingTaskKey.Facility, OnboardingTaskKey.Server);
        response.Tasks[0].Status.Should().Be(TaskDisplayStatus.Complete);
        response.Tasks[0].Values.Should().BeNull();
        response.Tasks[1].Values!.Value.GetRawText().Should().Be(DraftJson);
    }

    [Fact]
    public async Task GetTask_LinkFailure_StillThrows()
    {
        await SeedAsync(TaskRows.Complete(OnboardingTaskKey.Facility));
        _facility.Setup(h => h.ReadFromLinkAsync(TaskRows.FacilityId, It.IsAny<OnboardingTaskWorkflow>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new LinkServiceException("Tenant", "GetFacility", 503, null, null));

        var act = () => CreateService().GetTaskAsync(OnboardingTaskKey.Facility);

        await act.Should().ThrowAsync<LinkServiceException>();
    }

    [Fact]
    public async Task TestServerConnection_RecordsTheTest_AndKeepsTheDataHash()
    {
        var row = TaskRows.InProgress(OnboardingTaskKey.Server, dataHash: "H-saved", draftJson: DraftJson);
        row.RowVersion = [1, 2, 3];
        await SeedAsync(TaskRows.Complete(OnboardingTaskKey.Facility), row);
        _userContext.Setup(u => u.IsFacilityAdmin).Returns(true);
        _server.Setup(h => h.EvaluateDraft(DraftJson)).Returns(Evaluation(DraftJson, new ServerTaskValues { FhirServerBaseUrl = "https://draft" }));
        _writeLock.Setup(l => l.AcquireAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(Mock.Of<IFacilityWriteLockHandle>());
        _administration.Setup(a => a.TestFhirConnectionAsync("https://draft", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConnectionResult { Success = true, MessageKey = "ok" });

        var before = await CreateService().GetTaskAsync(OnboardingTaskKey.Server);
        var tested = await CreateService().TestServerConnectionAsync([1, 2, 3]);
        var after = await CreateService().GetTaskAsync(OnboardingTaskKey.Server);

        before.DataHash.Should().Be("H-saved");
        before.Evidence.ConnectionTest.Should().BeNull();
        tested.DataHash.Should().Be("H-saved");
        after.DataHash.Should().Be("H-saved");
        after.Evidence.ConnectionTest!.Success.Should().BeTrue();
    }

    private static Mock<IOnboardingTaskHandler> Handler(OnboardingTaskKey key)
    {
        var handler = new Mock<IOnboardingTaskHandler>();
        handler.Setup(h => h.Key).Returns(key);
        return handler;
    }

    private static TaskEvaluation Evaluation(string json, object? values = null) => new()
    {
        Values = values ?? new object(),
        ValuesJson = JsonDocument.Parse(json).RootElement.Clone(),
        Errors = new Dictionary<string, string[]>(),
        IsMissingRequired = false,
        DataHash = "H"
    };

    private async Task SeedAsync(params OnboardingTask[] rows)
    {
        await using var context = new NhsnAppDbContext(_options);
        context.Facilities.Add(new NhsnFacility { FacilityId = TaskRows.FacilityId, Vendor = EhrVendor.Epic });
        context.OnboardingTasks.AddRange(rows);
        await context.SaveChangesAsync();
    }

    private OnboardingTaskService CreateService()
    {
        var store = new OnboardingTaskStore(new NhsnAppDbContext(_options), _userContext.Object, NullLogger<OnboardingTaskStore>.Instance);
        return new OnboardingTaskService(
            store,
            new OnboardingResetEffects(store, Mock.Of<IReportGateway>(), Mock.Of<IOnboardingCompletionService>(), Mock.Of<IMrnIntakeService>()),
            _userContext.Object,
            _writeLock.Object,
            [_facility.Object, _server.Object, _hsloc.Object],
            _administration.Object,
            Mock.Of<IPatientListGateway>(),
            Mock.Of<ICensusSnapshotService>(),
            Mock.Of<IReportGateway>(),
            Mock.Of<IFacilityProvisioningService>(),
            Mock.Of<ICernerCensusValidator>(),
            NullLogger<OnboardingTaskService>.Instance);
    }
}
