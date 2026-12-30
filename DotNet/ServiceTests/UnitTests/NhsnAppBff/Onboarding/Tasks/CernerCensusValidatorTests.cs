using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class CernerCensusValidatorTests
{
    private const string Facility = "F1";

    private static readonly PoiTaskValues Values = new()
    {
        Vendor = EhrVendor.Cerner,
        SftpHost = "sftp.example.org",
        SftpPort = 22,
        SftpRemoteDirectory = "/census",
        AcquisitionFrequency = "PT1H"
    };

    private static readonly SftpCredentialsRequest Credentials = new() { Username = "svc", Password = "pw" };

    private readonly Mock<ISftpFileGateway> _files = new();
    private readonly Mock<ISftpConfigurationGateway> _sftp = new();
    private readonly Mock<IPatientListGateway> _lists = new();
    private readonly FacilityMemoryCache<IReadOnlyList<SftpFile>> _cache = new(new MemoryCache(new MemoryCacheOptions()), "sftp-files", 30);
    private readonly CernerCensusValidator _validator;

    public CernerCensusValidatorTests()
    {
        var handler = new PoiTaskHandler(
            _lists.Object, _sftp.Object, Mock.Of<ICensusConfigurationGateway>(), Mock.Of<ICensusSnapshotService>(), Mock.Of<IFacilityGateway>());
        _validator = new CernerCensusValidator(handler, _files.Object, _cache);
    }

    private static SftpFile File(string name, params string[] ids) => new()
    {
        FileName = name,
        QueriedAt = DateTimeOffset.UtcNow,
        PatientIds = ids,
        Patients = ids.Select(id => new CensusPatient { Id = id }).ToList()
    };

    private void Returns(bool success, params SftpFile[] files) =>
        _files.Setup(g => g.TestConnectionWithPreviewAsync(It.IsAny<SftpConfig>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SftpPreviewResult(new ConnectionResult { Success = success, MessageKey = "k" }, files));

    [Fact]
    public async Task Validate_TestsWithTheTypedCredentials_ThenSavesThem()
    {
        Returns(true, File("a.dat", "p1"));

        await _validator.ValidateAsync(Facility, Values, Credentials);

        _sftp.Verify(g => g.SaveCredentialsAsync(Facility, "svc", "pw", It.IsAny<CancellationToken>()), Times.Once);
        _files.Verify(g => g.TestConnectionWithPreviewAsync(
            It.Is<SftpConfig>(c => c.Host == "sftp.example.org" && c.RemoteDirectory == "/census" && c.Username == "svc" && c.Password == "pw"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Validate_AFailedTest_SavesNothing()
    {
        Returns(false);

        await _validator.ValidateAsync(Facility, Values, Credentials);

        _sftp.VerifyNoOtherCalls();
        _lists.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Validate_EveryFileHasPatients_AllFilesRead_AndCachesTheFiles()
    {
        Returns(true, File("a.dat", "p1", "p2"), File("b.dat", "p3"));

        var outcome = await _validator.ValidateAsync(Facility, Values, Credentials);

        outcome.AllFilesRead.Should().BeTrue();
        outcome.Files.Select(f => f.PatientCount).Should().Equal(2, 1);
        _cache.Get(Facility).Should().HaveCount(2);
    }

    [Fact]
    public async Task Validate_AFileWithNoPatients_IsUnreadable_AndNotAllRead()
    {
        Returns(true, File("a.dat", "p1"), File("empty.dat"));

        var outcome = await _validator.ValidateAsync(Facility, Values, Credentials);

        outcome.AllFilesRead.Should().BeFalse();
        outcome.Files.Single(f => f.FileName == "empty.dat").Readable.Should().BeFalse();
    }

    [Fact]
    public async Task Validate_NoFiles_IsNotAllRead()
    {
        Returns(true);

        (await _validator.ValidateAsync(Facility, Values, Credentials)).AllFilesRead.Should().BeFalse();
    }

    [Fact]
    public async Task Validate_AFailedTest_DropsTheEarlierFiles()
    {
        Returns(true, File("a.dat", "p1"));
        await _validator.ValidateAsync(Facility, Values, Credentials);
        Returns(false);

        var outcome = await _validator.ValidateAsync(Facility, Values, Credentials);

        outcome.AllFilesRead.Should().BeFalse();
        _cache.Get(Facility).Should().BeNull();
    }

    [Fact]
    public async Task Validate_UsernameHash_IsOneWay_AndStableForTheSameUsername()
    {
        Returns(true, File("a.dat", "p1"));

        var first = await _validator.ValidateAsync(Facility, Values, Credentials);
        var second = await _validator.ValidateAsync(Facility, Values, Credentials);
        var other = await _validator.ValidateAsync(Facility, Values, new SftpCredentialsRequest { Username = "other", Password = "pw" });

        first.UsernameHash.Should().Be(second.UsernameHash).And.NotContain("svc");
        other.UsernameHash.Should().NotBe(first.UsernameHash);
    }
}
