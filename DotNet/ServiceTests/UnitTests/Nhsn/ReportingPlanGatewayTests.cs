using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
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

namespace UnitTests.Nhsn;

/// <summary>
/// The Reporting Plan step's read of a facility's real plan (LEGLINK-1776): what the BFF asks DMRP
/// for, and what it makes of each answer DMRP can give.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportingPlanGatewayTests
{
    private const string FacilityId = "facility-1";

    private readonly Mock<IDmrpServiceClient> _dmrp = new(MockBehavior.Strict);

    private ReportingPlanGateway BuildSut() => new(
        _dmrp.Object,
        new Mock<IMeasureEvalServiceClient>(MockBehavior.Strict).Object,
        Mock.Of<IWebHostEnvironment>(),
        NullLogger<ReportingPlanGateway>.Instance);

    private void DmrpAnswers(CancellationToken cancellationToken, params FacilityReportingPlanPeriodModel[] periods) =>
        DmrpAnswers(cancellationToken, new LinkApiResponse<PagedConfigModel<FacilityReportingPlanPeriodModel>>
        {
            StatusCode = 200,
            Body = new PagedConfigModel<FacilityReportingPlanPeriodModel> { Records = [.. periods] }
        });

    // The look-ahead the step shows, and nothing that writes: six periods, one page of six, and no
    // refresh. A setup that matched any arguments would let a refresh through unnoticed.
    private void DmrpAnswers(CancellationToken cancellationToken,
        LinkApiResponse<PagedConfigModel<FacilityReportingPlanPeriodModel>> response) =>
        _dmrp.Setup(c => c.GetFacilityReportingPlanPeriodsAsync(FacilityId, 6, null, false, 6, 1, cancellationToken))
            .ReturnsAsync(response);

    private static FacilityReportingPlanPeriodModel Period(int year, int month, params FacilityReportingPlanMeasureModel[] measures) => new()
    {
        ReportingYear = year,
        ReportingMonth = month,
        Measures = [.. measures]
    };

    private static FacilityReportingPlanMeasureModel Measure(string? name, bool isReporting = true, Frequency? frequency = Frequency.Monthly) =>
        new() { Measure = name, DQM = "dqm", IsReporting = isReporting, Frequency = frequency };

    [Fact]
    public async Task GetReportingPlan_ReturnsOneRowPerPeriod_InDateOrder_WithEachMeasuresFrequency()
    {
        using var cancellation = new CancellationTokenSource();
        DmrpAnswers(cancellation.Token,
            Period(2027, 1, Measure("ACH Monthly"), Measure("ACH Daily", frequency: Frequency.Daily)),
            Period(2026, 12, Measure("ACH Monthly")));

        var plan = await BuildSut().GetReportingPlanAsync(FacilityId, cancellation.Token);

        Assert.Collection(plan.Rows,
            row =>
            {
                Assert.Equal((2026, 12, "December"), (row.Year, row.MonthNumber, row.Month));
                Assert.Equal([("ACH Monthly", (Frequency?)Frequency.Monthly)], row.Measures.Select(m => (m.Name, m.Frequency)));
            },
            row =>
            {
                Assert.Equal((2027, 1, "January"), (row.Year, row.MonthNumber, row.Month));
                Assert.Equal(
                    [("ACH Monthly", (Frequency?)Frequency.Monthly), ("ACH Daily", (Frequency?)Frequency.Daily)],
                    row.Measures.Select(m => (m.Name, m.Frequency)));
            });
        _dmrp.VerifyAll();
    }

    [Fact]
    public async Task GetReportingPlan_FacilityWithNoPlan_ReturnsNoRows()
    {
        // What DMRP answers for a facility Tenant has not created yet, which is every new facility
        // on its first pass through the step.
        DmrpAnswers(CancellationToken.None);

        var plan = await BuildSut().GetReportingPlanAsync(FacilityId);

        Assert.Empty(plan.Rows);
    }

    [Fact]
    public async Task GetReportingPlan_LeavesOutMeasuresTheFacilityIsNotReporting_AndUnnamedOnes()
    {
        DmrpAnswers(CancellationToken.None,
            Period(2026, 12,
                Measure("ACH Monthly"),
                Measure("Withdrawn Measure", isReporting: false),
                Measure(null),
                Measure("  ")));

        var plan = await BuildSut().GetReportingPlanAsync(FacilityId);

        Assert.Equal(["ACH Monthly"], Assert.Single(plan.Rows).Measures.Select(m => m.Name));
    }

    [Fact]
    public async Task GetReportingPlan_NamesAMeasureOnce_WhenTwoMappingsShareItsName()
    {
        DmrpAnswers(CancellationToken.None,
            Period(2026, 12, Measure("ACH Monthly"), Measure("ACH Monthly", frequency: Frequency.Daily)));

        var plan = await BuildSut().GetReportingPlanAsync(FacilityId);

        var measure = Assert.Single(Assert.Single(plan.Rows).Measures);
        Assert.Equal(("ACH Monthly", (Frequency?)Frequency.Monthly), (measure.Name, measure.Frequency));
    }

    // The table shows every month of the look-ahead, so a period with nothing to report keeps its
    // row and shows no measures.
    [Fact]
    public async Task GetReportingPlan_KeepsAPeriodWithNothingToReport_WithNoMeasures()
    {
        DmrpAnswers(CancellationToken.None,
            Period(2026, 12, Measure("Withdrawn Measure", isReporting: false)),
            Period(2027, 1, Measure("ACH Monthly")));

        var plan = await BuildSut().GetReportingPlanAsync(FacilityId);

        Assert.Collection(plan.Rows,
            row => Assert.Empty(row.Measures),
            row => Assert.Single(row.Measures));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(502)]
    public async Task GetReportingPlan_DmrpFails_ThrowsRatherThanReportingAnEmptyPlan(int statusCode)
    {
        // 404 included: with the DMRP module switched off Tenant has no such route. That is "the
        // plan could not be read", not "this facility has no plan".
        DmrpAnswers(CancellationToken.None,
            new LinkApiResponse<PagedConfigModel<FacilityReportingPlanPeriodModel>> { StatusCode = statusCode });

        var ex = await Assert.ThrowsAsync<LinkServiceException>(() => BuildSut().GetReportingPlanAsync(FacilityId));

        Assert.Equal(statusCode, ex.StatusCode);
    }
}
