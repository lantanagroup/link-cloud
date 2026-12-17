using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using Microsoft.EntityFrameworkCore;
using Moq;
using Moq.AutoMock;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Nhsn;

/// <summary>
/// Which Phase 1 step save provisions the facility (measure enrollment and query plan). DMRP rejects
/// an enrollment for a facility Tenant does not hold, so only the facility-info save, which writes
/// the facility to Tenant, provisions, and only after that write. What provisioning does on failure
/// or cancellation is FacilityProvisioningService's, covered by FacilityProvisioningServiceTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class OnboardingWriteServiceProvisioningTests : IDisposable
{
    private const string FacilityId = "17150";
    private const string ReportingPlanStep = "reporting-plan";
    private const string FacilityInfoStep = "facility-info";

    private readonly AutoMocker _mocker = new();
    private readonly NhsnAppDbContext _dbContext;
    private readonly List<string> _calls = [];

    public OnboardingWriteServiceProvisioningTests()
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

        _mocker.GetMock<IFacilityGateway>()
            .Setup(g => g.SaveAsync(It.IsAny<FacilityInfo>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("save-facility"))
            .Returns(Task.CompletedTask);
        Provisioning
            .Setup(p => p.ProvisionAsync(FacilityId, It.IsAny<EhrVendor?>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("provision"))
            .Returns(Task.CompletedTask);
    }

    private Mock<IFacilityProvisioningService> Provisioning => _mocker.GetMock<IFacilityProvisioningService>();

    public void Dispose()
    {
        _dbContext.Dispose();
    }

    [Fact]
    public async Task FacilityInfoSave_ProvisionsAfterTheFacilityIsWrittenToTenant()
    {
        await _mocker.CreateInstance<OnboardingWriteService>().SaveAsync(DraftAt(FacilityInfoStep));

        Assert.Equal(["save-facility", "provision"], _calls);
    }

    [Fact]
    public async Task FacilityInfoSave_ProvisionsForTheVendorBeingSaved()
    {
        var draft = DraftAt(FacilityInfoStep) with { FacilityInfo = new FacilityInfoSection { Vendor = EhrVendor.Epic } };

        await _mocker.CreateInstance<OnboardingWriteService>().SaveAsync(draft);

        Provisioning.Verify(p => p.ProvisionAsync(FacilityId, EhrVendor.Epic, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReportingPlanSave_ProvisionsNothing()
    {
        await _mocker.CreateInstance<OnboardingWriteService>().SaveAsync(DraftAt(ReportingPlanStep));

        Assert.Empty(_calls);
        Assert.Equal(ReportingPlanStep, (await _dbContext.Facilities.SingleAsync()).CurrentStepId);
    }

    private static FacilityDraftResponse DraftAt(string stepId)
    {
        return new FacilityDraftResponse { CurrentStepId = stepId };
    }
}
