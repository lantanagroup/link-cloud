using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.FacilityAdministration;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.FacilityAdministration;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Nhsn;

[Trait("Category", "UnitTests")]
public class FhirServerUrlProtectionTests
{
    private const string FacilityId = "17150";

    private readonly Mock<IFacilityGateway> _facilityGateway = new();
    private readonly Mock<IFhirConfigurationGateway> _fhirGateway = new();
    private readonly Mock<IFacilityHostGuard> _hostGuard = new();

    [Theory]
    [InlineData("https://ehr.example.org/fhir", "ehr.example.org")]
    [InlineData("http://127.0.0.1:8072/fhir", "127.0.0.1")]
    [InlineData("http://[::1]:8072/fhir", "::1")]
    public async Task UpdateFhirServerInfoAsync_BlockedHost_IsNotSaved(string url, string host)
    {
        _hostGuard
            .Setup(g => g.IsBlockedAsync(host, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var exception = await Assert.ThrowsAsync<InvalidFhirConfigurationException>(() =>
            BuildSut().UpdateFhirServerInfoAsync(FacilityId, BuildRequest(url)));

        Assert.Equal("invalidFhirServerBaseUrl", exception.ErrorCode);
        _fhirGateway.Verify(
            g => g.SaveAsync(It.IsAny<FhirConfigurationSave>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateFhirServerInfoAsync_AllowedHost_IsSaved()
    {
        const string url = "https://ehr.example.org/fhir";
        _facilityGateway
            .Setup(g => g.GetAsync(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FacilityInfo { FacilityId = FacilityId, TimeZone = "America/Chicago" });

        await BuildSut().UpdateFhirServerInfoAsync(FacilityId, BuildRequest(url));

        _fhirGateway.Verify(
            g => g.SaveAsync(It.Is<FhirConfigurationSave>(s => s.FhirServerBaseUrl == url),
                             It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(502)]
    public async Task TestFhirConnectionAsync_Failure_ReportsDataAcquisitionReason(int dataAcquisitionStatus)
    {
        const string reason = "The FHIR server at http://10.0.0.1/metadata responded with HTTP 404 (Not Found).";
        var dataAcquisition = new Mock<IDataAcquisitionServiceClient>();
        dataAcquisition
            .Setup(c => c.ValidateFhirServerConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<FhirServerConnectionResult>
            {
                StatusCode = dataAcquisitionStatus,
                Body = dataAcquisitionStatus == 200 ? new FhirServerConnectionResult(false, reason) : null,
                RawBody = $$"""{"detail":"{{reason}}"}"""
            });

        var result = await BuildSut(new FhirConfigurationGateway(dataAcquisition.Object))
            .TestFhirConnectionAsync("http://10.0.0.1");

        Assert.False(result.Success);
        Assert.Equal("fhirServerInfo.messages.testFailure", result.MessageKey);
        Assert.Equal(reason, result.Detail);
    }

    [Fact]
    public async Task TestFhirConnectionAsync_Success_HasNoDetail()
    {
        var dataAcquisition = new Mock<IDataAcquisitionServiceClient>();
        dataAcquisition
            .Setup(c => c.ValidateFhirServerConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<FhirServerConnectionResult>
            {
                StatusCode = 200,
                Body = new FhirServerConnectionResult(true)
            });

        var result = await BuildSut(new FhirConfigurationGateway(dataAcquisition.Object))
            .TestFhirConnectionAsync("https://ehr.example.org/fhir");

        Assert.True(result.Success);
        Assert.Null(result.Detail);
    }

    private FacilityAdministrationService BuildSut(IFhirConfigurationGateway? fhirGateway = null) =>
        new(null!,
            Mock.Of<INhsnUserContext>(),
            Mock.Of<IFacilityWriteLock>(),
            _facilityGateway.Object,
            fhirGateway ?? _fhirGateway.Object,
            Mock.Of<IQueryDispatchGateway>(),
            _hostGuard.Object);

    private static UpdateFhirServerInfoRequest BuildRequest(string url) =>
        new() { FhirServerBaseUrl = url, MaxConcurrentRequests = 1 };
}
