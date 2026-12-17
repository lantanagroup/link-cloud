using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.DMRP;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding;

[Trait("Category", "UnitTests")]
public sealed class ReportingPlanGatewayEnrollmentTests : IDisposable
{
    private const string Dqm = NhsnAppConstants.AchMonthlyDqm;
    private const string MeasureName = NhsnAppConstants.AchMonthlyMeasureName;
    private const string MappingId = "mapping-1";

    private readonly Mock<IDmrpServiceClient> _dmrp = new();
    private readonly Mock<IMeasureEvalServiceClient> _measureEval = new();
    private readonly string _contentRoot = Directory.CreateTempSubdirectory().FullName;
    private readonly ReportingPlanGateway _gateway;

    public ReportingPlanGatewayEnrollmentTests()
    {
        var bundleDirectory = Directory.CreateDirectory(Path.Combine(_contentRoot, NhsnAppConstants.StaticAssetsDirectory, NhsnAppConstants.MeasureDefinitionsDirectory));
        File.WriteAllText(Path.Combine(bundleDirectory.FullName, $"{Dqm}.json"), "{\"id\":\"" + Dqm + "\"}");

        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.ContentRootPath).Returns(_contentRoot);

        _gateway = new ReportingPlanGateway(_dmrp.Object, _measureEval.Object, environment.Object, NullLogger<ReportingPlanGateway>.Instance);

        _dmrp
            .Setup(d => d.SearchMeasureMappingsAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Frequency?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<PagedConfigModel<MeasureMappingModel>>
            {
                StatusCode = 200,
                Body = new PagedConfigModel<MeasureMappingModel>
                {
                    Records = [new MeasureMappingModel { Id = MappingId, Measure = MeasureName, DQM = Dqm }]
                }
            });

        SetupPlans(new FacilityReportingPlanModel { MeasureMappingId = MappingId, IsReporting = true });
    }

    [Fact]
    public async Task Enroll_MeasureDefinitionMissing_LoadsItBeforeEnrolling()
    {
        SetupDefinitions("[]");
        _measureEval
            .Setup(m => m.PutMeasureDefinitionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 200 });

        await _gateway.EnsureFacilityEnrolledInMeasureAsync("100");

        _measureEval.Verify(m => m.PutMeasureDefinitionAsync(It.Is<string>(bundle => bundle.Contains(Dqm)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Enroll_MeasureDefinitionAlreadyLoaded_DoesNotSendTheBundle()
    {
        SetupDefinitions($"[{{\"id\":\"{Dqm}\"}}]");

        await _gateway.EnsureFacilityEnrolledInMeasureAsync("100");

        _measureEval.Verify(m => m.PutMeasureDefinitionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Enroll_MappingSeededByHandUnderTheSpacedName_IsReusedAndAlreadyEnrolledReturnsFalse()
    {
        SetupDefinitions($"[{{\"id\":\"{Dqm}\"}}]");

        var enrolled = await _gateway.EnsureFacilityEnrolledInMeasureAsync("100");

        enrolled.Should().BeFalse();
        _dmrp.Verify(d => d.SearchMeasureMappingsAsync(MeasureName, It.IsAny<string?>(), It.IsAny<Frequency?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
        _dmrp.Verify(d => d.CreateMeasureMappingAsync(It.IsAny<MeasureMappingModel>(), It.IsAny<CancellationToken>()), Times.Never);
        _dmrp.Verify(d => d.CreateFacilityReportingPlanAsync(It.IsAny<FacilityReportingPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Enroll_EnrollmentWasWithdrawn_SwitchesItBackOn()
    {
        SetupDefinitions($"[{{\"id\":\"{Dqm}\"}}]");
        SetupPlans(new FacilityReportingPlanModel { Id = "plan-1", MeasureMappingId = MappingId, Component = "MSC", ReportingMonth = 12, ReportingYear = 2026, IsReporting = false });
        _dmrp
            .Setup(d => d.UpdateFacilityReportingPlanAsync("plan-1", It.IsAny<FacilityReportingPlanUpdateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<FacilityReportingPlanModel> { StatusCode = 202 });

        var enrolled = await _gateway.EnsureFacilityEnrolledInMeasureAsync("100");

        enrolled.Should().BeTrue();
        _dmrp.Verify(d => d.UpdateFacilityReportingPlanAsync("plan-1", It.Is<FacilityReportingPlanUpdateRequest>(r => r.IsReporting == true && r.ReportingMonth == 12 && r.MeasureMappingId == MappingId), It.IsAny<CancellationToken>()), Times.Once);
        _dmrp.Verify(d => d.CreateFacilityReportingPlanAsync(It.IsAny<FacilityReportingPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private void SetupPlans(params FacilityReportingPlanModel[] plans) =>
        _dmrp
            .Setup(d => d.GetFacilityReportingPlansForFacilityAsync(It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<bool?>(), It.IsAny<int?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<List<FacilityReportingPlanModel>> { StatusCode = 200, Body = [.. plans] });

    private void SetupDefinitions(string body) =>
        _measureEval
            .Setup(m => m.GetAllMeasureDefinitionsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<string> { StatusCode = 200, Body = body });

    public void Dispose() => Directory.Delete(_contentRoot, recursive: true);
}
