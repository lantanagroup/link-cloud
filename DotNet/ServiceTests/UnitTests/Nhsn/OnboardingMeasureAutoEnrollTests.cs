using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Moq.AutoMock;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Nhsn;

/// <summary>
/// Measure auto-enrollment during onboarding. DMRP rejects a reporting plan for a facility Tenant
/// does not hold, and a new facility is created by the facility-info save, one save after
/// reporting-plan - so which save enrolls depends on whether the facility exists yet.
/// </summary>
[Trait("Category", "UnitTests")]
public class OnboardingMeasureAutoEnrollTests : IDisposable
{
    private const string FacilityId = "17150";
    private const string ReportingPlanStep = "reporting-plan";
    private const string FacilityInfoStep = "facility-info";

    private readonly AutoMocker _mocker = new();
    private readonly NhsnAppDbContext _dbContext;
    private readonly List<string> _calls = [];

    public OnboardingMeasureAutoEnrollTests()
    {
        _dbContext = new NhsnAppDbContext(
            new DbContextOptionsBuilder<NhsnAppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _mocker.Use(_dbContext);

        var userContext = _mocker.GetMock<INhsnUserContext>();
        userContext.Setup(c => c.RequireFacilityId()).Returns(FacilityId);
        userContext.SetupGet(c => c.ExternalUserId).Returns("tester");

        _mocker.GetMock<IFacilityWriteLock>()
            .Setup(l => l.AcquireAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IFacilityWriteLockHandle>());
        _mocker.GetMock<IOnboardingDraftStore>()
            .Setup(s => s.GetAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StoredDraft());

        Facilities.Setup(g => g.SaveAsync(It.IsAny<FacilityInfo>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("save-facility"))
            .Returns(Task.CompletedTask);
        ReportingPlans.Setup(g => g.EnsureFacilityEnrolledInMeasureAsync(FacilityId, It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("enroll"))
            .ReturnsAsync(true);
    }

    private Mock<IFacilityGateway> Facilities => _mocker.GetMock<IFacilityGateway>();

    private Mock<IReportingPlanGateway> ReportingPlans => _mocker.GetMock<IReportingPlanGateway>();

    private Mock<ILogger<OnboardingWriteService>> Logger => _mocker.GetMock<ILogger<OnboardingWriteService>>();

    public void Dispose()
    {
        _dbContext.Dispose();
    }

    [Fact]
    public async Task FacilityInfoSave_EnrollsOnceTheFacilityHasBeenSaved()
    {
        await CreateService().SaveAsync(DraftAt(FacilityInfoStep));

        Assert.Equal(["save-facility", "enroll"], _calls);
        // The facility was written a moment ago, so there is nothing to look up first.
        Facilities.Verify(g => g.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        AssertNoErrorLogged();
    }

    [Fact]
    public async Task ReportingPlanSave_FacilityNotYetInTenant_DefersEnrollmentWithoutAnError()
    {
        TenantHasFacility(false);

        await CreateService().SaveAsync(DraftAt(ReportingPlanStep));

        Assert.Empty(_calls);
        AssertNoErrorLogged();
    }

    [Fact]
    public async Task ReportingPlanSave_FacilityAlreadyInTenant_Enrolls()
    {
        TenantHasFacility(true);

        await CreateService().SaveAsync(DraftAt(ReportingPlanStep));

        Assert.Equal(["enroll"], _calls);
        AssertNoErrorLogged();
    }

    [Theory]
    [InlineData(ReportingPlanStep)]
    [InlineData(FacilityInfoStep)]
    public async Task Save_EnrollmentFails_StillSavesTheStepAndLogsTheFailure(string stepId)
    {
        TenantHasFacility(true);
        ReportingPlans.Setup(g => g.EnsureFacilityEnrolledInMeasureAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DMRP is unavailable."));

        await CreateService().SaveAsync(DraftAt(stepId));

        Assert.Equal(stepId, (await _dbContext.Facilities.SingleAsync()).CurrentStepId);
        Assert.Single(ErrorsLogged());
    }

    [Fact]
    public async Task ReportingPlanSave_TenantLookupFails_StillSavesTheStepAndLogsTheFailure()
    {
        Facilities.Setup(g => g.GetAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Tenant is unavailable."));

        await CreateService().SaveAsync(DraftAt(ReportingPlanStep));

        Assert.Equal(ReportingPlanStep, (await _dbContext.Facilities.SingleAsync()).CurrentStepId);
        Assert.Empty(_calls);
        Assert.Single(ErrorsLogged());
    }

    [Theory]
    [InlineData(ReportingPlanStep)]
    [InlineData(FacilityInfoStep)]
    public async Task Save_AutoEnrollDisabled_NeverEnrolls(string stepId)
    {
        TenantHasFacility(true);

        await CreateService(autoEnroll: false).SaveAsync(DraftAt(stepId));

        Assert.DoesNotContain("enroll", _calls);
        Facilities.Verify(g => g.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Save_CallerCancelsDuringEnrollment_IsNotSwallowed()
    {
        using var cancellation = new CancellationTokenSource();
        ReportingPlans.Setup(g => g.EnsureFacilityEnrolledInMeasureAsync(FacilityId, It.IsAny<CancellationToken>()))
            .Callback(cancellation.Cancel)
            .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService().SaveAsync(DraftAt(FacilityInfoStep), cancellation.Token));

        AssertNoErrorLogged();
    }

    private OnboardingWriteService CreateService(bool autoEnroll = true)
    {
        _mocker.Use(Options.Create(new MeasureReportingAutoEnrollSettings { Enabled = autoEnroll }));
        _mocker.Use(Options.Create(new QueryPlanAutoSeedSettings()));
        return _mocker.CreateInstance<OnboardingWriteService>();
    }

    private void TenantHasFacility(bool exists)
    {
        Facilities.Setup(g => g.GetAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(exists ? new FacilityInfo { FacilityId = FacilityId } : null);
    }

    private static FacilityDraftResponse DraftAt(string stepId)
    {
        return new FacilityDraftResponse { CurrentStepId = stepId };
    }

    private List<IInvocation> ErrorsLogged()
    {
        return Logger.Invocations
            .Where(i => i.Method.Name == nameof(ILogger.Log) && (LogLevel)i.Arguments[0] == LogLevel.Error)
            .ToList();
    }

    private void AssertNoErrorLogged()
    {
        Assert.Empty(ErrorsLogged());
    }
}
