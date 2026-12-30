using LantanaGroup.Link.Report.Controllers;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using SubmissionStatus = LantanaGroup.Link.Report.Domain.Enums.SubmissionStatus;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// The <c>patientReportingStatuses</c> parameter of <c>GET api/entries/search</c>.
///
/// The controller only hands the statuses on. The filtering itself is covered in ReportEntryManagerTests
/// and, on SQL Server, in PatientReportingStatusSearchSqlServerTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportEntryControllerSearchTests
{
    [Fact]
    public async Task Search_PassesThePatientReportingStatusesToTheSearch()
    {
        var harness = new Harness();

        await harness.Controller.Search(
            patientReportingStatuses: [PatientReportingStatus.Failed, PatientReportingStatus.NotSubmitted]);

        Assert.Equal(
            [PatientReportingStatus.Failed, PatientReportingStatus.NotSubmitted],
            harness.PatientReportingStatuses);
    }

    [Fact]
    public async Task Search_WithoutThem_AsksForNoPatientReportingStatus()
    {
        var harness = new Harness();

        await harness.Controller.Search(reportingStatuses: [ReportingStatus.PatientIdentified]);

        Assert.True(harness.Searched);
        Assert.Null(harness.PatientReportingStatuses);
    }

    [Fact]
    public async Task Search_StopsWithTheRequest()
    {
        var harness = new Harness();
        using var aborted = new CancellationTokenSource();
        harness.Controller.HttpContext.RequestAborted = aborted.Token;

        await harness.Controller.Search();

        Assert.Equal(aborted.Token, harness.CancellationToken);
    }

    private sealed class Harness
    {
        public Harness()
        {
            var manager = new Mock<IReportEntryManager>();
            manager
                .Setup(m => m.SearchAsync(
                    It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>(),
                    It.IsAny<List<ReportingStatus>?>(), It.IsAny<List<SubmissionStatus>?>(), It.IsAny<bool>(),
                    It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<SortOrder?>(),
                    It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>(),
                    It.IsAny<List<PatientReportingStatus>?>()))
                .Returns((string? _, string? _, Guid? _, List<ReportingStatus>? _, List<SubmissionStatus>? _,
                          bool _, string? _, string? _, SortOrder? _, int pageSize, int pageNumber,
                          CancellationToken cancellationToken,
                          List<PatientReportingStatus>? patientReportingStatuses) =>
                {
                    Searched = true;
                    CancellationToken = cancellationToken;
                    PatientReportingStatuses = patientReportingStatuses;
                    return Task.FromResult(new PagedConfigModel<ReportEntryModel>(
                        [], new PaginationMetadata(pageSize, pageNumber, 0)));
                });

            Controller = new ReportEntryController(
                Mock.Of<ILogger<ReportEntryController>>(),
                Mock.Of<IDatabase>(),
                manager.Object,
                Mock.Of<IReportScheduledManager>())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
        }

        public ReportEntryController Controller { get; }

        public bool Searched { get; private set; }

        public CancellationToken CancellationToken { get; private set; }

        public List<PatientReportingStatus>? PatientReportingStatuses { get; private set; }
    }
}
