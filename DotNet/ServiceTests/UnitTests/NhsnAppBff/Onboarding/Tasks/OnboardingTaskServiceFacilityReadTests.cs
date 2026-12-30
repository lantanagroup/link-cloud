using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class OnboardingTaskServiceFacilityReadTests
{
    [Fact]
    public async Task GetFacilityTask_TakesTheVendorFromTheFacility_WhenTenantHoldsNone()
    {
        var options = new DbContextOptionsBuilder<NhsnAppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var dbContext = new NhsnAppDbContext(options);
        dbContext.Facilities.Add(new NhsnFacility { FacilityId = TaskRows.FacilityId, Vendor = EhrVendor.Epic, CreatedBy = "user-1" });
        await dbContext.SaveChangesAsync();

        var userContext = new Mock<INhsnUserContext>();
        userContext.Setup(u => u.RequireFacilityId()).Returns(TaskRows.FacilityId);
        var facilityGateway = new Mock<IFacilityGateway>();
        facilityGateway.Setup(g => g.GetAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FacilityInfo { FacilityId = TaskRows.FacilityId, TimeZone = "America/Anchorage" });

        var referenceData = new Mock<IReferenceDataService>();
        referenceData.Setup(r => r.GetTimezones()).Returns([]);

        var store = new OnboardingTaskStore(dbContext, userContext.Object, NullLogger<OnboardingTaskStore>.Instance);
        var service = new OnboardingTaskService(
            store,
            new OnboardingResetEffects(store, Mock.Of<IReportGateway>(), Mock.Of<IOnboardingCompletionService>(), Mock.Of<IMrnIntakeService>()),
            userContext.Object,
            Mock.Of<IFacilityWriteLock>(),
            [new FacilityTaskHandler(facilityGateway.Object, referenceData.Object, userContext.Object)],
            Mock.Of<IFacilityAdministrationService>(),
            Mock.Of<IPatientListGateway>(),
            Mock.Of<ICensusSnapshotService>(),
            Mock.Of<IReportGateway>(),
            Mock.Of<IFacilityProvisioningService>(),
            Mock.Of<ICernerCensusValidator>(),
            NullLogger<OnboardingTaskService>.Instance);

        var detail = await service.GetTaskAsync(OnboardingTaskKey.Facility);

        detail.Values!.Value.GetProperty("vendor").GetString().Should().Be("Epic");
        detail.Values!.Value.GetProperty("timeZone").GetString().Should().Be("America/Anchorage");
    }
}
