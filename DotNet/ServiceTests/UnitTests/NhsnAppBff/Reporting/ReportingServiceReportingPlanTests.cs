using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Reporting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Reporting;

[Trait("Category", "UnitTests")]
public class ReportingServiceReportingPlanTests
{
    private const string FacilityId = "facility-1";

    private readonly Mock<IReportingPlanGateway> _reportingPlanGateway = new();
    private readonly ReportingService _service;

    public ReportingServiceReportingPlanTests()
    {
        var userContext = new Mock<INhsnUserContext>();
        userContext.Setup(context => context.RequireFacilityId()).Returns(FacilityId);

        _service = new ReportingService(
            Mock.Of<IFacilityGateway>(),
            Mock.Of<IReportGateway>(),
            Mock.Of<IReportBlobStorageClient>(),
            Mock.Of<IDataAcquisitionGateway>(),
            Mock.Of<IAcknowledgementService>(),
            Mock.Of<IValidationGateway>(),
            _reportingPlanGateway.Object,
            userContext.Object,
            NullLogger<ReportingService>.Instance);
    }

    [Fact]
    public async Task GetReportingPlanAsync_ReadsThePlanForTheTokensFacility()
    {
        var plan = new ReportingPlan { Rows = [] };
        using var cancellation = new CancellationTokenSource();
        _reportingPlanGateway
            .Setup(gateway => gateway.GetReportingPlanAsync(FacilityId, cancellation.Token))
            .ReturnsAsync(plan);

        var result = await _service.GetReportingPlanAsync(cancellation.Token);

        result.Should().BeSameAs(plan);
    }

    [Fact]
    public async Task GetAvailableMeasuresAsync_ReadsTheMeasuresForTheTokensFacility()
    {
        IReadOnlyList<AvailableMeasure> measures =
            [new AvailableMeasure { Name = "NHSN ACH", DigitalQualityMeasure = "ACH" }];
        using var cancellation = new CancellationTokenSource();
        _reportingPlanGateway
            .Setup(gateway => gateway.GetAvailableMeasuresAsync(FacilityId, cancellation.Token))
            .ReturnsAsync(measures);

        var result = await _service.GetAvailableMeasuresAsync(cancellation.Token);

        result.Should().BeSameAs(measures);
    }
}
