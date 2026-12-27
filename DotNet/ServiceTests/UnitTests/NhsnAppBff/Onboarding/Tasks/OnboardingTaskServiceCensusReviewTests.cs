using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

// The checks ReviewCensusAsync makes before it takes the write lock. They throw before the database,
// the lock or any gateway is touched, so the DbContext is not needed and the lock is verified unused.
[Trait("Category", "UnitTests")]
public class OnboardingTaskServiceCensusReviewTests
{
    private static readonly byte[] IfMatch = [1, 2, 3];

    private readonly Mock<INhsnUserContext> _userContext = new();
    private readonly Mock<IFacilityWriteLock> _writeLock = new();
    private readonly OnboardingTaskService _service;

    public OnboardingTaskServiceCensusReviewTests()
    {
        _userContext.Setup(u => u.RequireFacilityId()).Returns(TaskRows.FacilityId);
        _userContext.Setup(u => u.IsFacilityAdmin).Returns(true);

        var store = new OnboardingTaskStore(null!, _userContext.Object, NullLogger<OnboardingTaskStore>.Instance);
        _service = new OnboardingTaskService(
            store,
            new OnboardingResetEffects(store, Mock.Of<IReportGateway>(), Mock.Of<IOnboardingCompletionService>(), Mock.Of<IMrnIntakeService>()),
            _userContext.Object,
            _writeLock.Object,
            Array.Empty<IOnboardingTaskHandler>(),
            Mock.Of<IFacilityAdministrationService>(),
            Mock.Of<IPatientListGateway>(),
            Mock.Of<ICensusSnapshotService>(),
            Mock.Of<IReportGateway>(),
            Mock.Of<IFacilityProvisioningService>(),
            Mock.Of<ICernerCensusValidator>(),
            NullLogger<OnboardingTaskService>.Instance);
    }

    // {"answer": 7} binds to the enum, so the service is the last line of defence.
    [Fact]
    public async Task UndefinedAnswer_Throws422WithInvalidOption_BeforeTheLockIsTaken()
    {
        var act = () => _service.ReviewCensusAsync((CensusReviewAnswer)7, null, IfMatch);

        var thrown = (await act.Should().ThrowAsync<OnboardingTaskValidationException>()).Which;
        thrown.Task.Should().Be(OnboardingTaskKey.Poi);
        thrown.Errors.Should().ContainKey("answer").WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidOption);
        _writeLock.Verify(l => l.AcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The permission check stays first, so a non-admin learns nothing about what is valid.
    [Fact]
    public async Task NonAdmin_Gets403BeforeTheAnswerIsChecked()
    {
        _userContext.Setup(u => u.IsFacilityAdmin).Returns(false);

        var act = () => _service.ReviewCensusAsync((CensusReviewAnswer)7, null, IfMatch);

        await act.Should().ThrowAsync<FacilityAdminRequiredException>();
    }
}
