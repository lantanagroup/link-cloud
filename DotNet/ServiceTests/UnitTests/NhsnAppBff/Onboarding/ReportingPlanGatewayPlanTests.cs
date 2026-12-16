using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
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

// The reporting plan table's rows: the month travels as a number for the UI to name in the reader's
// language, with the English name kept for UI bundles cached before the number existed.
[Trait("Category", "UnitTests")]
public class ReportingPlanGatewayPlanTests
{
    private readonly Mock<IDmrpServiceClient> _dmrp = new();
    private readonly ReportingPlanGateway _gateway;

    public ReportingPlanGatewayPlanTests()
    {
        _gateway = new ReportingPlanGateway(_dmrp.Object, Mock.Of<IMeasureEvalServiceClient>(), Mock.Of<IWebHostEnvironment>(),
            NullLogger<ReportingPlanGateway>.Instance);
    }

    [Fact]
    public async Task GetReportingPlan_GivesEachRowItsMonthNumberAndEnglishName_InDateOrder()
    {
        _dmrp
            .Setup(d => d.GetFacilityReportingPlanPeriodsAsync("100", It.IsAny<int?>(), It.IsAny<bool?>(), It.IsAny<bool>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<PagedConfigModel<FacilityReportingPlanPeriodModel>>
            {
                StatusCode = 200,
                Body = new PagedConfigModel<FacilityReportingPlanPeriodModel>
                {
                    Records =
                    [
                        new FacilityReportingPlanPeriodModel { ReportingYear = 2027, ReportingMonth = 1 },
                        new FacilityReportingPlanPeriodModel { ReportingYear = 2026, ReportingMonth = 12 }
                    ]
                }
            });

        var plan = await _gateway.GetReportingPlanAsync("100");

        plan.Rows.Select(row => (row.Year, row.MonthNumber, row.Month)).Should().Equal(
            (2026, 12, "December"),
            (2027, 1, "January"));
    }
}
