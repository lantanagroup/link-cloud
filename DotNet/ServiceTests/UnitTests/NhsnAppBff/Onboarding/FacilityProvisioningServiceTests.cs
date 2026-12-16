using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding;

[Trait("Category", "UnitTests")]
public class FacilityProvisioningServiceTests
{
    private const string FacilityId = "100";

    private readonly Mock<IReportingPlanGateway> _reportingPlans = new();
    private readonly Mock<IDataAcquisitionGateway> _dataAcquisition = new();
    private readonly Mock<IQueryPlanTemplateProvider> _templates = new();

    private FacilityProvisioningService CreateService(bool enroll = true, bool queryPlan = true) => new(
        _reportingPlans.Object,
        _dataAcquisition.Object,
        _templates.Object,
        Options.Create(new MeasureReportingAutoEnrollSettings { Enabled = enroll }),
        Options.Create(new QueryPlanAutoSeedSettings { Enabled = queryPlan }),
        NullLogger<FacilityProvisioningService>.Instance);

    [Fact]
    public async Task Provision_BothFlagsOn_EnrollsAndSeedsAQueryPlanWithTheFacilityId()
    {
        var template = new CreateQueryPlanRequestApiModel { FacilityId = "105" };
        _dataAcquisition.Setup(d => d.GetQueryPlanAsync(FacilityId, NhsnAppConstants.OperationalQueryPlanType, It.IsAny<CancellationToken>())).ReturnsAsync((QueryPlan?)null);
        _templates.Setup(t => t.GetTemplateAsync(EhrVendor.Epic, It.IsAny<CancellationToken>())).ReturnsAsync(template);

        await CreateService().ProvisionAsync(FacilityId, EhrVendor.Epic);

        _reportingPlans.Verify(r => r.EnsureFacilityEnrolledInMeasureAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
        _dataAcquisition.Verify(d => d.CreateQueryPlanAsync(FacilityId, It.Is<CreateQueryPlanRequestApiModel>(p => p.FacilityId == FacilityId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Provision_FacilityAlreadyHasAQueryPlan_LeavesItAlone()
    {
        _dataAcquisition.Setup(d => d.GetQueryPlanAsync(FacilityId, NhsnAppConstants.OperationalQueryPlanType, It.IsAny<CancellationToken>())).ReturnsAsync(new QueryPlan { ReportId = "report-1", PlanJson = "{}" });

        await CreateService().ProvisionAsync(FacilityId, EhrVendor.Epic);

        _templates.Verify(t => t.GetTemplateAsync(It.IsAny<EhrVendor>(), It.IsAny<CancellationToken>()), Times.Never);
        _dataAcquisition.Verify(d => d.CreateQueryPlanAsync(It.IsAny<string>(), It.IsAny<CreateQueryPlanRequestApiModel>(), It.IsAny<CancellationToken>()), Times.Never);
        _dataAcquisition.Verify(d => d.UpdateQueryPlanAsync(It.IsAny<string>(), It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Provision_FlagsOff_CallsNothing()
    {
        await CreateService(enroll: false, queryPlan: false).ProvisionAsync(FacilityId, EhrVendor.Epic);

        _reportingPlans.VerifyNoOtherCalls();
        _dataAcquisition.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Provision_NoVendorYet_EnrollsButSkipsTheQueryPlan()
    {
        await CreateService().ProvisionAsync(FacilityId, null);

        _reportingPlans.Verify(r => r.EnsureFacilityEnrolledInMeasureAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
        _dataAcquisition.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Provision_EnrollmentFails_DoesNotThrowAndStillSeedsTheQueryPlan()
    {
        _reportingPlans.Setup(r => r.EnsureFacilityEnrolledInMeasureAsync(FacilityId, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("DMRP down"));
        _templates.Setup(t => t.GetTemplateAsync(EhrVendor.Epic, It.IsAny<CancellationToken>())).ReturnsAsync(new CreateQueryPlanRequestApiModel());

        var act = () => CreateService().ProvisionAsync(FacilityId, EhrVendor.Epic);

        await act.Should().NotThrowAsync();
        _dataAcquisition.Verify(d => d.CreateQueryPlanAsync(FacilityId, It.IsAny<CreateQueryPlanRequestApiModel>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Provision_Cancelled_Propagates()
    {
        _reportingPlans.Setup(r => r.EnsureFacilityEnrolledInMeasureAsync(FacilityId, It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        var act = () => CreateService().ProvisionAsync(FacilityId, EhrVendor.Epic);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
