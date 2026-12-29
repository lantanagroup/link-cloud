using ClosedXML.Excel;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding;

[Trait("Category", "UnitTests")]
public class WorksheetHslocCodesServiceTests : IDisposable
{
    private static readonly string ShippedWorksheets = Path.Combine(
        AppContext.BaseDirectory, "Resources", "NHSN-App-BFF", NhsnAppConstants.StaticAssetsDirectory, DownloadConstants.WorksheetsDirectory);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "nhsn-hsloc-codes-" + Guid.NewGuid().ToString("N"));
    private readonly Mock<IReferenceDataService> _referenceData = new();

    public WorksheetHslocCodesServiceTests()
    {
        Directory.CreateDirectory(Worksheets);
    }

    private string Worksheets => Path.Combine(_root, NhsnAppConstants.StaticAssetsDirectory, DownloadConstants.WorksheetsDirectory);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Update_WritesTheCodesSortedIntoBothTemplates()
    {
        CopyTemplates();
        Codes(new HslocCode { Code = "1060-3", Display = "Medical Ward", CdcLabel = "IN:ACUTE:WARD:M" },
              new HslocCode { Code = "1027-2", Display = "Medical Critical Care" });

        var result = await CreateService().UpdateAsync();

        result.Status.Should().Be(HslocCodesUpdateStatus.Ok);
        result.CodeCount.Should().Be(2);
        result.Worksheets.Should().BeEquivalentTo([DownloadConstants.EpicFullWorksheet, DownloadConstants.CernerFullWorksheet]);
        foreach (var worksheet in result.Worksheets!)
        {
            using var workbook = new XLWorkbook(Path.Combine(Worksheets, worksheet));
            var codes = workbook.Worksheet(NhsnAppConstants.HslocCodesSheet);
            codes.Cell("A2").GetString().Should().Be("1027-2");
            codes.Cell("C2").GetString().Should().BeEmpty();
            codes.Cell("A3").GetString().Should().Be("1060-3");
            codes.Cell("B3").GetString().Should().Be("Medical Ward");
            codes.Cell("C3").GetString().Should().Be("IN:ACUTE:WARD:M");
            codes.LastRowUsed()!.RowNumber().Should().Be(3);
        }
    }

    [Fact]
    public async Task Update_KeepsTheHeaderRow()
    {
        CopyTemplates();
        var header = HeaderRow();
        Codes(new HslocCode { Code = "1060-3", Display = "Medical Ward" });

        await CreateService().UpdateAsync();

        header.Should().NotBeEmpty();
        HeaderRow().Should().Equal(header);
    }

    private List<string> HeaderRow()
    {
        using var workbook = new XLWorkbook(Path.Combine(Worksheets, DownloadConstants.EpicFullWorksheet));
        return workbook.Worksheet(NhsnAppConstants.HslocCodesSheet).Row(1).CellsUsed().Select(cell => cell.GetString()).ToList();
    }

    [Fact]
    public async Task Update_WithNoCodes_LeavesTheTemplatesAlone()
    {
        CopyTemplates();
        var before = await File.ReadAllBytesAsync(Path.Combine(Worksheets, DownloadConstants.EpicFullWorksheet));
        Codes();

        var result = await CreateService().UpdateAsync();

        result.Status.Should().Be(HslocCodesUpdateStatus.NoCodes);
        (await File.ReadAllBytesAsync(Path.Combine(Worksheets, DownloadConstants.EpicFullWorksheet))).Should().Equal(before);
    }

    [Fact]
    public async Task Update_WithATemplateMissing_ChangesNothing()
    {
        File.Copy(Path.Combine(ShippedWorksheets, DownloadConstants.EpicFullWorksheet), Path.Combine(Worksheets, DownloadConstants.EpicFullWorksheet));
        var before = await File.ReadAllBytesAsync(Path.Combine(Worksheets, DownloadConstants.EpicFullWorksheet));
        Codes(new HslocCode { Code = "1060-3", Display = "Medical Ward" });

        var result = await CreateService().UpdateAsync();

        result.Status.Should().Be(HslocCodesUpdateStatus.WorksheetsUnavailable);
        (await File.ReadAllBytesAsync(Path.Combine(Worksheets, DownloadConstants.EpicFullWorksheet))).Should().Equal(before);
    }

    private WorksheetHslocCodesService CreateService()
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.ContentRootPath).Returns(_root);
        return new WorksheetHslocCodesService(_referenceData.Object, environment.Object, NullLogger<WorksheetHslocCodesService>.Instance);
    }

    private void Codes(params HslocCode[] codes) =>
        _referenceData.Setup(r => r.GetHslocCodesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(codes);

    private void CopyTemplates()
    {
        foreach (var worksheet in new[] { DownloadConstants.EpicFullWorksheet, DownloadConstants.CernerFullWorksheet })
        {
            File.Copy(Path.Combine(ShippedWorksheets, worksheet), Path.Combine(Worksheets, worksheet));
        }
    }
}
