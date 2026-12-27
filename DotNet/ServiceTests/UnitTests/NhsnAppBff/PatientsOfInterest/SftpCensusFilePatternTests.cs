using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link.Mappers;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.PatientsOfInterest;

[Trait("Category", "UnitTests")]
public class SftpCensusFilePatternTests
{
    private const string Pattern = "lantana_census_extract_*.dat";

    [Fact]
    public void SavedConfiguration_ReadsOnlyTheCensusExtractFiles()
    {
        var payload = SftpConfigurationMapper.ToPayload(new SftpConfig { Host = "sftp.example.org", Port = 22, RemoteDirectory = "/" }, null);

        payload.AcquisitionConfigurations.Should().ContainSingle().Which.FileNamePattern.Should().Be(Pattern);
    }

    [Fact]
    public async Task Preview_ListsOnlyTheFilesTheSavedConfigurationWillRead()
    {
        var client = new Mock<IDataAcquisitionServiceClient>();
        client
            .Setup(c => c.TestSftpConnectionAsync(It.IsAny<SftpTestConnectionRequestApiModel>(), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<SftpTestConnectionResultApiModel>
            {
                StatusCode = 200,
                Body = new SftpTestConnectionResultApiModel
                {
                    Success = true,
                    Files =
                    [
                        new SftpTestFileApiModel { FileName = "lantana_census_extract_20260101_080000.dat" },
                        new SftpTestFileApiModel { FileName = "other_extract_20260101.dat" },
                        new SftpTestFileApiModel { FileName = "lantana_census_extract_20260101_080000.txt" }
                    ]
                }
            });

        var preview = await new SftpFileGateway(client.Object).TestConnectionWithPreviewAsync(
            new SftpConfig { Host = "sftp.example.org", Port = 22, RemoteDirectory = "/", Username = "u", Password = "p" });

        preview.Files.Select(file => file.FileName).Should().Equal("lantana_census_extract_20260101_080000.dat");
    }
}
