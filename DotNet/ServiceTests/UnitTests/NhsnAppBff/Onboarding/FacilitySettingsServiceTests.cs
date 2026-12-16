using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UnitTests.NhsnAppBff.Onboarding.Tasks;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding;

// The facility-level writes: choosing the EHR vendor and renaming the facility. Each test seeds an
// in-memory database through one context and acts through another, as two requests would, so what
// it asserts is what was saved. The write lock is a mock, so "nothing changes" on a failure is the
// handle never being committed plus the database still holding the seed.
[Trait("Category", "UnitTests")]
public class FacilitySettingsServiceTests
{
    private const string UserId = "user-1";
    private const string TokenName = "Token Facility";
    private const string FacilityNameField = "facilityName";

    private readonly DbContextOptions<NhsnAppDbContext> _options = new DbContextOptionsBuilder<NhsnAppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options;

    private readonly Mock<INhsnUserContext> _userContext = new();
    private readonly Mock<IFacilityWriteLock> _writeLock = new();
    private readonly Mock<IFacilityWriteLockHandle> _lockHandle = new();
    private readonly Mock<IFacilityGateway> _facilityGateway = new();
    private readonly Mock<IFacilityProvisioningService> _provisioning = new();
    private readonly Mock<IMrnIntakeService> _mrnIntake = new();
    private readonly Mock<IReportGateway> _reportGateway = new();
    private readonly Mock<IOnboardingCompletionService> _completion = new();

    public FacilitySettingsServiceTests()
    {
        _userContext.Setup(u => u.RequireFacilityId()).Returns(TaskRows.FacilityId);
        _userContext.Setup(u => u.IsFacilityAdmin).Returns(true);
        _userContext.Setup(u => u.ExternalUserId).Returns(UserId);
        _userContext.Setup(u => u.FacilityName).Returns(TokenName);
        _writeLock.Setup(l => l.AcquireAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(_lockHandle.Object);
        _reportGateway.Setup(g => g.ListReportsAsync(TaskRows.FacilityId, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Reports());
    }

    [Fact]
    public async Task SelectVendor_NonAdmin_Throws403()
    {
        _userContext.Setup(u => u.IsFacilityAdmin).Returns(false);

        var act = () => CreateService(NewContext()).SelectVendorAsync(EhrVendor.Epic);

        await act.Should().ThrowAsync<FacilityAdminRequiredException>();
        _writeLock.Verify(l => l.AcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // {"vendor": 7} binds to the enum, so the service is the last line of defence.
    [Fact]
    public async Task SelectVendor_UndefinedValue_Throws422InvalidOption_BeforeTheLockIsTaken()
    {
        var act = () => CreateService(NewContext()).SelectVendorAsync((EhrVendor)7);

        var thrown = (await act.Should().ThrowAsync<OnboardingTaskValidationException>()).Which;
        thrown.Task.Should().Be(OnboardingTaskKey.Facility);
        thrown.Errors.Should().ContainKey(OnboardingTaskErrorCodes.VendorField).WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidOption);
        _writeLock.Verify(l => l.AcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SelectVendor_NonAdminWithUndefinedValue_Gets403First()
    {
        _userContext.Setup(u => u.IsFacilityAdmin).Returns(false);

        var act = () => CreateService(NewContext()).SelectVendorAsync((EhrVendor)7);

        await act.Should().ThrowAsync<FacilityAdminRequiredException>();
    }

    [Fact]
    public async Task SelectVendor_SameVendor_ChangesNothing()
    {
        await SeedAsync(EhrVendor.Epic, rows: TaskRows.AllComplete());

        var response = await CreateService(NewContext()).SelectVendorAsync(EhrVendor.Epic);

        response.Tasks.Should().OnlyContain(task => task.Status == TaskDisplayStatus.Complete);
        _lockHandle.Verify(h => h.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        _facilityGateway.VerifyNoOtherCalls();
        _provisioning.VerifyNoOtherCalls();
        (await ReadRowsAsync()).Should().OnlyContain(row => row.Status == OnboardingTaskStatus.Complete);
    }

    [Fact]
    public async Task SelectVendor_FirstChoice_StoresItAndResetsNothing()
    {
        await SeedAsync(vendor: null, rows: []);

        var response = await CreateService(NewContext()).SelectVendorAsync(EhrVendor.Epic);

        var facility = await ReadFacilityAsync();
        facility.Vendor.Should().Be(EhrVendor.Epic);
        facility.OnboardingStatus.Should().Be(OnboardingStatus.InProgress);
        facility.LastModifiedBy.Should().Be(UserId);
        response.Tasks.Single(task => task.Key == OnboardingTaskKey.Facility).Status.Should().Be(TaskDisplayStatus.Ready);
        _lockHandle.Verify(h => h.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
        _facilityGateway.VerifyNoOtherCalls();
        _provisioning.VerifyNoOtherCalls();
        _mrnIntake.VerifyNoOtherCalls();
        _completion.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SelectVendor_FirstChoiceAfterFacilityDetails_WritesTenantAndProvisions()
    {
        await SeedAsync(vendor: null, rows: [TaskRows.Complete(OnboardingTaskKey.Facility)]);

        await CreateService(NewContext()).SelectVendorAsync(EhrVendor.Epic);

        _facilityGateway.Verify(g => g.SaveAsync(
            It.Is<FacilityInfo>(info => info.FacilityId == TaskRows.FacilityId && info.Vendor == EhrVendor.Epic &&
                                        info.FacilityName == null && info.TimeZone == null),
            It.IsAny<CancellationToken>()), Times.Once);
        _provisioning.Verify(p => p.ProvisionAsync(TaskRows.FacilityId, EhrVendor.Epic, It.IsAny<CancellationToken>()), Times.Once);
        (await ReadRowsAsync()).Should().OnlyContain(row => row.Status == OnboardingTaskStatus.Complete);
    }

    [Fact]
    public async Task SelectVendor_Change_ResetsTheVendorDependentsAndWithdrawsTheirSignOffs()
    {
        await SeedAsync(EhrVendor.Epic, rows: TaskRows.AllComplete());
        _mrnIntake.Setup(m => m.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MrnIntakeResponse { SampleSource = MrnSampleSource.Census });

        await CreateService(NewContext()).SelectVendorAsync(EhrVendor.Cerner);

        var rows = await ReadRowsAsync();
        rows.Where(row => row.Status == OnboardingTaskStatus.InProgress).Select(row => row.TaskKey).Should().BeEquivalentTo(
            [OnboardingTaskKey.Poi, OnboardingTaskKey.Mrn, OnboardingTaskKey.Test, OnboardingTaskKey.Status]);
        rows.Where(row => row.Status == OnboardingTaskStatus.InProgress).Should()
            .OnlyContain(row => row.RecheckReason == OnboardingTaskKey.Facility);
        (await ReadFacilityAsync()).Vendor.Should().Be(EhrVendor.Cerner);

        var acknowledgements = await ReadAcknowledgementsAsync();
        acknowledgements.Should().OnlyContain(a => !a.Accepted && a.AcceptedByExternalUserId == UserId);
        acknowledgements.Should().ContainSingle(a => a.Kind == AcknowledgementKind.CensusAccuracy);
        acknowledgements.Where(a => a.Kind == AcknowledgementKind.ReportAccuracy).Select(a => a.ContextId).Should()
            .BeEquivalentTo(["report-1", "report-2"]);
        _completion.Verify(c => c.MarkIncompleteAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()), Times.Once);
        _facilityGateway.Verify(g => g.SaveAsync(
            It.Is<FacilityInfo>(info => info.Vendor == EhrVendor.Cerner && info.FacilityName == null),
            It.IsAny<CancellationToken>()), Times.Once);
        _provisioning.Verify(p => p.ProvisionAsync(TaskRows.FacilityId, EhrVendor.Cerner, It.IsAny<CancellationToken>()), Times.Once);
        _lockHandle.Verify(h => h.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SelectVendor_ChangeWithUploadedMrnSamples_KeepsMrnComplete()
    {
        await SeedAsync(EhrVendor.Epic, rows: TaskRows.AllComplete());
        _mrnIntake.Setup(m => m.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MrnIntakeResponse { SampleSource = MrnSampleSource.Upload });

        await CreateService(NewContext()).SelectVendorAsync(EhrVendor.Cerner);

        (await ReadRowsAsync()).Single(row => row.TaskKey == OnboardingTaskKey.Mrn).Status.Should().Be(OnboardingTaskStatus.Complete);
    }

    [Fact]
    public async Task SelectVendor_ChangeWithOnlyEarlyTasksComplete_ResetsNothing()
    {
        await SeedAsync(EhrVendor.Epic, rows:
            [TaskRows.Complete(OnboardingTaskKey.Facility), TaskRows.Complete(OnboardingTaskKey.Server)]);

        await CreateService(NewContext()).SelectVendorAsync(EhrVendor.Cerner);

        (await ReadRowsAsync()).Should().OnlyContain(row => row.Status == OnboardingTaskStatus.Complete);
        (await ReadAcknowledgementsAsync()).Should().BeEmpty();
        _mrnIntake.VerifyNoOtherCalls();
        _completion.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SelectVendor_TenantFails_CommitsNothing()
    {
        await SeedAsync(EhrVendor.Epic, rows: TaskRows.AllComplete());
        _facilityGateway.Setup(g => g.SaveAsync(It.IsAny<FacilityInfo>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Tenant down"));

        var act = () => CreateService(NewContext()).SelectVendorAsync(EhrVendor.Cerner);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _lockHandle.Verify(h => h.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        _provisioning.VerifyNoOtherCalls();
        (await ReadFacilityAsync()).Vendor.Should().Be(EhrVendor.Epic);
        (await ReadRowsAsync()).Should().OnlyContain(row => row.Status == OnboardingTaskStatus.Complete);
        (await ReadAcknowledgementsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task SelectVendor_NoFacilityRow_CreatesIt()
    {
        await CreateService(NewContext()).SelectVendorAsync(EhrVendor.Epic);

        var facility = await ReadFacilityAsync();
        facility.Vendor.Should().Be(EhrVendor.Epic);
        facility.CreatedBy.Should().Be(UserId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("St Mary's <b>North</b>")]
    public async Task Rename_MissingOrUnsafeName_Throws422InvalidFormat_BeforeTheLockIsTaken(string? name)
    {
        var act = () => CreateService(NewContext()).RenameFacilityAsync(name);

        var thrown = (await act.Should().ThrowAsync<OnboardingTaskValidationException>()).Which;
        thrown.Task.Should().Be(OnboardingTaskKey.Facility);
        thrown.Errors.Should().ContainKey(FacilityNameField).WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidFormat);
        _writeLock.Verify(l => l.AcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Rename_NameOverTheLimit_Throws422TooLong()
    {
        var act = () => CreateService(NewContext()).RenameFacilityAsync(new string('a', 101));

        var thrown = (await act.Should().ThrowAsync<OnboardingTaskValidationException>()).Which;
        thrown.Errors.Should().ContainKey(FacilityNameField).WhoseValue.Should().Equal(OnboardingTaskErrorCodes.TooLong);
    }

    [Fact]
    public async Task Rename_NonAdmin_Throws403BeforeTheNameIsChecked()
    {
        _userContext.Setup(u => u.IsFacilityAdmin).Returns(false);

        var act = () => CreateService(NewContext()).RenameFacilityAsync(null);

        await act.Should().ThrowAsync<FacilityAdminRequiredException>();
    }

    [Theory]
    [InlineData("Stored Name", "Stored Name")]
    [InlineData(null, TokenName)]
    public async Task Rename_NameAlreadyShown_ChangesNothing(string? storedName, string requested)
    {
        await SeedAsync(EhrVendor.Epic, rows: [TaskRows.Complete(OnboardingTaskKey.Facility)], facilityName: storedName);

        await CreateService(NewContext()).RenameFacilityAsync($"  {requested}  ");

        (await ReadFacilityAsync()).FacilityName.Should().Be(storedName);
        _lockHandle.Verify(h => h.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        _facilityGateway.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Rename_BeforeFacilityDetails_StoresTheTrimmedNameOnly()
    {
        await SeedAsync(EhrVendor.Epic, rows: []);

        await CreateService(NewContext()).RenameFacilityAsync("  Mercy & Grace  ");

        var facility = await ReadFacilityAsync();
        facility.FacilityName.Should().Be("Mercy & Grace");
        facility.LastModifiedBy.Should().Be(UserId);
        facility.OnboardingStatus.Should().Be(OnboardingStatus.NotStarted);
        _facilityGateway.VerifyNoOtherCalls();
        _provisioning.VerifyNoOtherCalls();
        _lockHandle.Verify(h => h.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Rename_AfterFacilityDetails_WritesOnlyTheNameToTenantAndProvisions()
    {
        await SeedAsync(EhrVendor.Epic, rows: TaskRows.AllComplete());

        await CreateService(NewContext()).RenameFacilityAsync("Mercy & Grace");

        _facilityGateway.Verify(g => g.SaveAsync(
            It.Is<FacilityInfo>(info => info.FacilityId == TaskRows.FacilityId && info.FacilityName == "Mercy & Grace" &&
                                        info.Vendor == null && info.TimeZone == null),
            It.IsAny<CancellationToken>()), Times.Once);
        _provisioning.Verify(p => p.ProvisionAsync(TaskRows.FacilityId, EhrVendor.Epic, It.IsAny<CancellationToken>()), Times.Once);
        (await ReadRowsAsync()).Should().OnlyContain(row => row.Status == OnboardingTaskStatus.Complete);
        (await ReadAcknowledgementsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Rename_TenantFails_CommitsNothing()
    {
        await SeedAsync(EhrVendor.Epic, rows: [TaskRows.Complete(OnboardingTaskKey.Facility)], facilityName: "Old Name");
        _facilityGateway.Setup(g => g.SaveAsync(It.IsAny<FacilityInfo>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Tenant down"));

        var act = () => CreateService(NewContext()).RenameFacilityAsync("New Name");

        await act.Should().ThrowAsync<InvalidOperationException>();
        _lockHandle.Verify(h => h.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        (await ReadFacilityAsync()).FacilityName.Should().Be("Old Name");
    }

    private FacilitySettingsService CreateService(NhsnAppDbContext dbContext)
    {
        var store = new OnboardingTaskStore(dbContext, _userContext.Object, NullLogger<OnboardingTaskStore>.Instance);
        return new FacilitySettingsService(
            store,
            new OnboardingResetEffects(store, _reportGateway.Object, _completion.Object, _mrnIntake.Object),
            _userContext.Object,
            _writeLock.Object,
            _facilityGateway.Object,
            _provisioning.Object,
            NullLogger<FacilitySettingsService>.Instance);
    }

    private NhsnAppDbContext NewContext() => new(_options);

    private async Task SeedAsync(EhrVendor? vendor, List<OnboardingTask> rows, string? facilityName = null)
    {
        await using var context = NewContext();
        context.Facilities.Add(new NhsnFacility { FacilityId = TaskRows.FacilityId, Vendor = vendor, FacilityName = facilityName });
        context.OnboardingTasks.AddRange(rows);
        await context.SaveChangesAsync();
    }

    private async Task<NhsnFacility> ReadFacilityAsync()
    {
        await using var context = NewContext();
        return await context.Facilities.SingleAsync(f => f.FacilityId == TaskRows.FacilityId);
    }

    private async Task<List<OnboardingTask>> ReadRowsAsync()
    {
        await using var context = NewContext();
        return await context.OnboardingTasks.Where(t => t.FacilityId == TaskRows.FacilityId).ToListAsync();
    }

    private async Task<List<Acknowledgement>> ReadAcknowledgementsAsync()
    {
        await using var context = NewContext();
        return await context.Acknowledgements.Where(a => a.FacilityId == TaskRows.FacilityId).ToListAsync();
    }

    private static Paged<ReportDetail> Reports() => new()
    {
        Items = [Report("report-1"), Report("report-2")],
        Page = 1,
        PageSize = 100,
        TotalCount = 2
    };

    private static ReportDetail Report(string reportId) => new()
    {
        ReportId = reportId,
        CreateDate = "2026-12-01T00:00:00Z",
        Status = "Complete"
    };
}
