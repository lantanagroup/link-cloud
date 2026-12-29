using System.Text.Json;
using ClosedXML.Excel;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using UnitTests.NhsnAppBff.Onboarding.Tasks;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding;

[Trait("Category", "UnitTests")]
public class WorksheetDownloadServiceTests : IDisposable
{
    private static readonly string ShippedRoot = Path.Combine(AppContext.BaseDirectory, "Resources", "NHSN-App-BFF");

    private readonly DbContextOptions<NhsnAppDbContext> _options = new DbContextOptionsBuilder<NhsnAppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options;

    private readonly Mock<INhsnUserContext> _userContext = new();
    private readonly List<string> _scratchRoots = [];

    public WorksheetDownloadServiceTests()
    {
        _userContext.Setup(u => u.RequireFacilityId()).Returns(TaskRows.FacilityId);
    }

    public void Dispose()
    {
        foreach (var root in _scratchRoots.Where(Directory.Exists))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    public static TheoryData<string, EhrVendor, string> EveryDownload()
    {
        var data = new TheoryData<string, EhrVendor, string>();
        foreach (var worksheetId in AllWorksheetIds)
        {
            foreach (var vendor in new[] { EhrVendor.Epic, EhrVendor.Cerner })
            {
                foreach (var locale in new[] { "en-US", "es" })
                {
                    data.Add(worksheetId, vendor, locale);
                }
            }
        }

        return data;
    }

    private static readonly string[] AllWorksheetIds =
    [
        DownloadConstants.WorksheetIds.Full,
        DownloadConstants.WorksheetIds.ServerConnection,
        DownloadConstants.WorksheetIds.HslocMappings,
        DownloadConstants.WorksheetIds.EncounterMappings,
        DownloadConstants.WorksheetIds.PatientsOfInterest,
        DownloadConstants.WorksheetIds.FacilityIdentity
    ];

    [Theory]
    [MemberData(nameof(EveryDownload))]
    public async Task EveryShippedWorksheet_BuildsInEveryLocale(string worksheetId, EhrVendor vendor, string locale)
    {
        await SeedAsync(vendor);

        var result = await CreateService(ShippedRoot).GetAsync(worksheetId, locale);

        result.Status.Should().Be(WorksheetDownloadStatus.Ok);
        result.Locale.Should().Be(locale);
        using var workbook = Open(result);
        workbook.Worksheets.Should().NotBeEmpty();
    }

    [Fact]
    public async Task UnknownWorksheet_IsRefused()
    {
        await SeedAsync(EhrVendor.Epic);

        var result = await CreateService(ShippedRoot).GetAsync("no-such-sheet", "en-US");

        result.Status.Should().Be(WorksheetDownloadStatus.UnknownWorksheet);
        result.Content.Should().BeNull();
    }

    [Theory]
    [InlineData("../es")]
    [InlineData(@"en-US\..\es")]
    public async Task InvalidLocale_IsRefused(string locale)
    {
        await SeedAsync(EhrVendor.Epic);

        var result = await CreateService(ShippedRoot).GetAsync(DownloadConstants.WorksheetIds.Full, locale);

        result.Status.Should().Be(WorksheetDownloadStatus.InvalidLocale);
    }

    [Theory]
    [InlineData(DownloadConstants.WorksheetIds.Full)]
    [InlineData(DownloadConstants.WorksheetIds.PatientsOfInterest)]
    [InlineData(DownloadConstants.WorksheetIds.FacilityIdentity)]
    public async Task VendorWorksheet_BeforeAVendorIsChosen_IsRefused(string worksheetId)
    {
        await SeedAsync(vendor: null);

        var result = await CreateService(ShippedRoot).GetAsync(worksheetId, "en-US");

        result.Status.Should().Be(WorksheetDownloadStatus.VendorNotSelected);
    }

    [Theory]
    [InlineData(DownloadConstants.WorksheetIds.ServerConnection)]
    [InlineData(DownloadConstants.WorksheetIds.HslocMappings)]
    [InlineData(DownloadConstants.WorksheetIds.EncounterMappings)]
    public async Task StepWorksheet_SameForEveryVendor_IsServedBeforeAVendorIsChosen(string worksheetId)
    {
        await SeedAsync(vendor: null);

        var result = await CreateService(ShippedRoot).GetAsync(worksheetId, "en-US");

        result.Status.Should().Be(WorksheetDownloadStatus.Ok);
    }

    [Fact]
    public async Task FullWorksheet_KeepsEveryTab_AndIsNamedForDownload()
    {
        await SeedAsync(EhrVendor.Epic);

        var result = await CreateService(ShippedRoot).GetAsync(DownloadConstants.WorksheetIds.Full, "en-US");

        result.FileName.Should().Be(DownloadConstants.FullWorksheetName);
        using var workbook = Open(result);
        workbook.Worksheets.Select(sheet => sheet.Name).Should().Contain(
        [
            NhsnAppConstants.WorksheetTabs.ServerInfo,
            NhsnAppConstants.WorksheetTabs.PatientsOfInterest,
            NhsnAppConstants.WorksheetTabs.Hsloc,
            NhsnAppConstants.WorksheetTabs.EncounterMappings,
            NhsnAppConstants.WorksheetTabs.FacilityIdentity
        ]);
    }

    [Fact]
    public async Task HslocWorksheet_KeepsOnlyItsTabAndTheCodeList()
    {
        await SeedAsync(EhrVendor.Cerner);

        var result = await CreateService(ShippedRoot).GetAsync(DownloadConstants.WorksheetIds.HslocMappings, "en-US");

        result.FileName.Should().Be(DownloadConstants.HslocWorksheetName);
        using var workbook = Open(result);
        workbook.Worksheets.Select(sheet => sheet.Name).Should().BeEquivalentTo(
            [NhsnAppConstants.WorksheetTabs.Hsloc, NhsnAppConstants.HslocCodesSheet]);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("es")]
    public async Task Text_IsWrittenFromTheRequestedLocalesFile(string locale)
    {
        await SeedAsync(EhrVendor.Epic);

        var result = await CreateService(ShippedRoot).GetAsync(DownloadConstants.WorksheetIds.Full, locale);

        using var workbook = Open(result);
        foreach (var (tab, address) in new[] { ("HSLOC", "A1"), ("HSLOC", "A2"), ("encounter_mappings", "A2"), ("facility_identity", "A4") })
        {
            workbook.Worksheet(tab).Cell(address).GetString().Should().Be(ShippedText(locale, "epic", tab, address));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("fr")]
    public async Task LocaleWithNoText_FallsBackToEnglish(string? locale)
    {
        await SeedAsync(EhrVendor.Epic);

        var result = await CreateService(ShippedRoot).GetAsync(DownloadConstants.WorksheetIds.HslocMappings, locale);

        result.Status.Should().Be(WorksheetDownloadStatus.Ok);
        result.Locale.Should().Be(NhsnAppConstants.DefaultLocale);
        using var workbook = Open(result);
        workbook.Worksheet("HSLOC").Cell("A1").GetString().Should().Be(ShippedText("en-US", "epic", "HSLOC", "A1"));
    }

    [Fact]
    public async Task MissingTemplate_IsUnavailable()
    {
        await SeedAsync(EhrVendor.Epic);

        var result = await CreateService(ScratchRoot()).GetAsync(DownloadConstants.WorksheetIds.Full, "en-US");

        result.Status.Should().Be(WorksheetDownloadStatus.AssetsUnavailable);
    }

    [Fact]
    public async Task TextNamingACellTheTemplateLacks_IsMalformed()
    {
        await SeedAsync(EhrVendor.Epic);
        var root = ScratchRoot();
        CopyShipped(root, Path.Combine(NhsnAppConstants.StaticAssetsDirectory, DownloadConstants.WorksheetsDirectory, DownloadConstants.EpicFullWorksheet));
        var textDirectory = Directory.CreateDirectory(Path.Combine(root, "Localization", "en-US", NhsnAppConstants.WorksheetTextDirectory));
        await File.WriteAllTextAsync(
            Path.Combine(textDirectory.FullName, NhsnAppConstants.WorksheetTextIds.FullWorksheetEpic + NhsnAppConstants.WorksheetTextExtension),
            """{"sheets": {"HSLOC": {"Z999": "Nowhere"}}}""");

        var result = await CreateService(root).GetAsync(DownloadConstants.WorksheetIds.Full, "en-US");

        result.Status.Should().Be(WorksheetDownloadStatus.MalformedText);
    }

    private WorksheetDownloadService CreateService(string contentRoot)
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.Setup(e => e.ContentRootPath).Returns(contentRoot);
        var localization = new Mock<IOptionsMonitor<LocalizationSettings>>();
        localization.Setup(o => o.CurrentValue).Returns(new LocalizationSettings());

        return new WorksheetDownloadService(
            new OnboardingTaskStore(new NhsnAppDbContext(_options), _userContext.Object, NullLogger<OnboardingTaskStore>.Instance),
            localization.Object,
            environment.Object,
            NullLogger<WorksheetDownloadService>.Instance);
    }

    private async Task SeedAsync(EhrVendor? vendor)
    {
        await using var context = new NhsnAppDbContext(_options);
        context.Facilities.Add(new NhsnFacility { FacilityId = TaskRows.FacilityId, Vendor = vendor });
        await context.SaveChangesAsync();
    }

    private string ScratchRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "nhsn-worksheets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _scratchRoots.Add(root);
        return root;
    }

    private static void CopyShipped(string root, string relativePath)
    {
        var target = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(Path.Combine(ShippedRoot, relativePath), target);
    }

    private static string ShippedText(string locale, string vendor, string tab, string address)
    {
        var path = Path.Combine(ShippedRoot, "Localization", locale, NhsnAppConstants.WorksheetTextDirectory, $"full-worksheet-{vendor}.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("sheets").GetProperty(tab).GetProperty(address).GetString()!;
    }

    private static XLWorkbook Open(WorksheetDownloadResult result)
    {
        result.Content.Should().NotBeNull();
        return new XLWorkbook(new MemoryStream(result.Content!));
    }
}
