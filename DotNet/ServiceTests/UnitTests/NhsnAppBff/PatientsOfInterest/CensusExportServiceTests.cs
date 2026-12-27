using System.IO.Compression;
using System.Text;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Export;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.PatientsOfInterest;

[Trait("Category", "UnitTests")]
public class CensusExportServiceTests
{
    private const string FacilityId = "facility-1";
    private const string Header = "FHIR patient ID,Last name,First name";

    private const string SpanishPayload = """{"poiExport":{"headers":{"id":"ID de paciente FHIR","lastName":"Apellido","firstName":"Nombre"}}}""";

    private readonly Mock<ICensusSnapshotService> _snapshots = new();
    private readonly Mock<ILocalizationResourceService> _localization = new();
    private readonly FacilityMemoryCache<IReadOnlyList<SftpFile>> _sftpFiles = new(new MemoryCache(new MemoryCacheOptions()), "sftp-files", 30);
    private readonly CensusExportService _service;

    public CensusExportServiceTests()
    {
        var userContext = new Mock<INhsnUserContext>();
        userContext.Setup(user => user.RequireFacilityId()).Returns(FacilityId);

        _service = new CensusExportService(_snapshots.Object, new ExportFileService(), _localization.Object, userContext.Object, _sftpFiles, NullLogger<CensusExportService>.Instance);
    }

    [Fact]
    public async Task ExportList_WithALocale_HasItsHeaderRow()
    {
        SetupList(List(CensusListKeys.AdmitLt24, Patient("p1", "Smith", "Jane")));
        SetupLocalization("es", new LocalizationResourceResult(LocalizationResourceStatus.Ok, SpanishPayload));

        var export = (await _service.ExportListAsync(CensusListKeys.AdmitLt24, "es"))!;

        Text(export.Content).Should().Be("ID de paciente FHIR,Apellido,Nombre\r\np1,Smith,Jane\r\n");
    }

    [Fact]
    public async Task ExportAll_WithALocale_HasItsHeaderRowInEveryCsv()
    {
        _snapshots.Setup(s => s.GetListsAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CensusListKeys.All.Select(key => List(key, Patient("p1", "Smith", "Jane"))).ToList());
        SetupLocalization("es", new LocalizationResourceResult(LocalizationResourceStatus.Ok, SpanishPayload));

        var export = await _service.ExportAllAsync("es");

        using var archive = new ZipArchive(new MemoryStream(export.Content));
        archive.Entries.Should().OnlyContain(entry => new StreamReader(entry.Open(), Encoding.UTF8).ReadLine() == "ID de paciente FHIR,Apellido,Nombre");
    }

    [Theory]
    [InlineData(LocalizationResourceStatus.InvalidLocale, null)]
    [InlineData(LocalizationResourceStatus.NotFound, null)]
    [InlineData(LocalizationResourceStatus.Ok, "{}")]
    [InlineData(LocalizationResourceStatus.Ok, """{"poiExport":{"headers":{"id":"ID"}}}""")]
    public async Task ExportList_WhenTheLocaleHasNoHeaderText_FallsBackToEnglish(LocalizationResourceStatus status, string? payload)
    {
        SetupList(List(CensusListKeys.AdmitLt24, Patient("p1", "Smith", "Jane")));
        SetupLocalization("xx", new LocalizationResourceResult(status, payload));

        var export = (await _service.ExportListAsync(CensusListKeys.AdmitLt24, "xx"))!;

        Text(export.Content).Should().StartWith($"{Header}\r\n");
    }

    [Fact]
    public async Task ExportList_WithNoLocale_DoesNotLookUpText()
    {
        SetupList(List(CensusListKeys.AdmitLt24));

        await _service.ExportListAsync(CensusListKeys.AdmitLt24, " ");

        _localization.Verify(l => l.GetNamespaceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private void SetupLocalization(string locale, LocalizationResourceResult result) =>
        _localization.Setup(l => l.GetNamespaceAsync(locale, "onboarding", It.IsAny<CancellationToken>())).ReturnsAsync(result);

    [Fact]
    public async Task ExportList_IsACsvNamedForTheList_WithIdLastNameAndFirstName()
    {
        SetupList(List(CensusListKeys.AdmitLt24, Patient("p1", "Smith", "Jane"), Patient("p2", null, null)));

        var export = (await _service.ExportListAsync(CensusListKeys.AdmitLt24, null))!;

        export.ContentType.Should().Be("text/csv");
        export.FileName.Should().Be("census-admit-lt-24.csv");
        Text(export.Content).Should().Be($"{Header}\r\np1,Smith,Jane\r\np2,,\r\n");
    }

    [Fact]
    public async Task ExportList_UnknownList_IsNull()
    {
        _snapshots.Setup(s => s.GetListAsync(FacilityId, "nope", It.IsAny<CancellationToken>())).ReturnsAsync((CensusListResult?)null);

        (await _service.ExportListAsync("nope", null)).Should().BeNull();
    }

    [Fact]
    public async Task ExportAll_ZipsOneCsvPerList_InSlotOrder()
    {
        var lists = CensusListKeys.All.Reverse().Select(key => List(key, Patient($"{key}-p1", "Smith", "Jane"))).ToList();
        _snapshots.Setup(s => s.GetListsAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(lists);

        var export = await _service.ExportAllAsync(null);

        export.ContentType.Should().Be("application/zip");
        export.FileName.Should().Be("census-results-all-lists.zip");
        using var archive = new ZipArchive(new MemoryStream(export.Content));
        archive.Entries.Select(entry => entry.FullName).Should().Equal(CensusListKeys.All.Select(key => $"census-{key}.csv"));
        new StreamReader(archive.GetEntry($"census-{CensusListKeys.Discharge24To48}.csv")!.Open(), Encoding.UTF8).ReadToEnd()
            .Should().Be($"{Header}\r\n{CensusListKeys.Discharge24To48}-p1,Smith,Jane\r\n");
    }

    [Fact]
    public async Task ExportAll_AListTheSnapshotLacks_IsLeftOutOfTheZip()
    {
        var lists = CensusListKeys.All.Take(5).Select(key => List(key)).ToList();
        _snapshots.Setup(s => s.GetListsAsync(FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync(lists);

        var export = await _service.ExportAllAsync(null);

        using var archive = new ZipArchive(new MemoryStream(export.Content));
        archive.Entries.Should().HaveCount(5);
    }

    private static SftpFile File(string name, params CensusPatient[] patients) =>
        new() { FileName = name, QueriedAt = DateTimeOffset.UtcNow, PatientIds = patients.Select(p => p.Id).ToList(), Patients = patients };

    private static CensusPatient Admitted(string id, string last, string first, DateTime? admit) =>
        new() { Id = id, LastName = last, FirstName = first, AdmitDate = admit };

    [Fact]
    public async Task ExportSftpFile_IsACsvNamedForTheFile_WithAnAdmitDateColumn()
    {
        _sftpFiles.Set(FacilityId, [File("census_a.dat", Admitted("p1", "Doe", "Jane", new DateTime(2026, 1, 1, 8, 5, 0)), Admitted("p2", "Roe", "Rich", null))]);

        var export = (await _service.ExportSftpFileAsync("census_a.dat", null))!;

        export.FileName.Should().Be("census-census_a.csv");
        Text(export.Content).Should().Be("FHIR patient ID,Last name,First name,Admit date\r\np1,Doe,Jane,2026-01-01T08:05:00\r\np2,Roe,Rich,\r\n");
    }

    [Fact]
    public async Task ExportSftpFile_WithALocale_HasItsHeaderRow()
    {
        _sftpFiles.Set(FacilityId, [File("a.dat", Admitted("p1", "Doe", "Jane", null))]);
        SetupLocalization("es", new LocalizationResourceResult(LocalizationResourceStatus.Ok,
            """{"poiExport":{"headers":{"id":"ID","lastName":"Apellido","firstName":"Nombre","admitDate":"Fecha de ingreso"}}}"""));

        var export = (await _service.ExportSftpFileAsync("a.dat", "es"))!;

        Text(export.Content).Should().StartWith("ID,Apellido,Nombre,Fecha de ingreso\r\n");
    }

    [Fact]
    public async Task ExportSftpFile_ALocaleWithoutTheAdmitDateText_FallsBackToEnglish()
    {
        _sftpFiles.Set(FacilityId, [File("a.dat", Admitted("p1", "Doe", "Jane", null))]);
        SetupLocalization("es", new LocalizationResourceResult(LocalizationResourceStatus.Ok, SpanishPayload));

        var export = (await _service.ExportSftpFileAsync("a.dat", "es"))!;

        Text(export.Content).Should().StartWith("FHIR patient ID,Last name,First name,Admit date\r\n");
    }

    [Fact]
    public async Task ExportSftpFile_AFileTheValidationDidNotKeep_IsNull()
    {
        _sftpFiles.Set(FacilityId, [File("a.dat")]);

        (await _service.ExportSftpFileAsync("other.dat", null)).Should().BeNull();
    }

    [Fact]
    public async Task ExportAllSftpFiles_ZipsOneCsvPerFile()
    {
        _sftpFiles.Set(FacilityId, [File("a.dat", Admitted("p1", "Doe", "Jane", null)), File("b.dat", Admitted("p2", "Roe", "Rich", null))]);

        var export = (await _service.ExportAllSftpFilesAsync(null))!;

        export.FileName.Should().Be("census-results-all-files.zip");
        using var archive = new ZipArchive(new MemoryStream(export.Content));
        archive.Entries.Select(entry => entry.FullName).Should().Equal("census-a.csv", "census-b.csv");
    }

    [Fact]
    public async Task ExportAllSftpFiles_WithNothingKept_IsNull()
    {
        (await _service.ExportAllSftpFilesAsync(null)).Should().BeNull();
    }

    private void SetupList(CensusListResult list) =>
        _snapshots.Setup(s => s.GetListAsync(FacilityId, list.ListKey, It.IsAny<CancellationToken>())).ReturnsAsync(list);

    private static CensusListResult List(string key, params CensusPatient[] patients) =>
        new() { ListKey = key, PatientCount = patients.Length, Patients = patients };

    private static CensusPatient Patient(string id, string? lastName, string? firstName) =>
        new() { Id = id, LastName = lastName, FirstName = firstName };

    private static string Text(byte[] content) => new StreamReader(new MemoryStream(content), Encoding.UTF8).ReadToEnd();
}
