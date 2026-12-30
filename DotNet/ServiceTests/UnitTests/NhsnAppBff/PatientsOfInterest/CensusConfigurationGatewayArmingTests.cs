using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.Census;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.PatientsOfInterest;

[Trait("Category", "UnitTests")]
public class CensusConfigurationGatewayArmingTests
{
    private const string Facility = "100";
    private const string Frequency = "PT1H0M";

    private readonly Mock<ICensusServiceClient> _census = new();
    private readonly CensusConfigurationGateway _gateway;

    public CensusConfigurationGatewayArmingTests()
    {
        _gateway = new CensusConfigurationGateway(_census.Object);
    }

    [Fact]
    public async Task FirstSave_CreatesTheScheduleDisabled_SoOnlyCompletionArmsIt()
    {
        _census.Setup(c => c.GetCensusConfigAsync(Facility, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<CensusConfigApiModel> { StatusCode = 404 });
        CensusConfigApiModel? created = null;
        _census.Setup(c => c.CreateCensusConfigAsync(It.IsAny<CensusConfigApiModel>(), It.IsAny<CancellationToken>()))
            .Callback<CensusConfigApiModel, CancellationToken>((model, _) => created = model)
            .ReturnsAsync(new LinkApiResponse<CensusConfigApiModel> { StatusCode = 201, Body = new CensusConfigApiModel() });

        await _gateway.SaveAcquisitionFrequencyAsync(Facility, Frequency);

        created.Should().NotBeNull();
        created!.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task LaterSave_KeepsWhateverArmingTheScheduleAlreadyHas()
    {
        var existing = new CensusConfigApiModel { FacilityId = Facility, ScheduledTrigger = "0 0 0/2 * * ?", Enabled = true };
        _census.Setup(c => c.GetCensusConfigAsync(Facility, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<CensusConfigApiModel> { StatusCode = 200, Body = existing });
        CensusConfigApiModel? updated = null;
        _census.Setup(c => c.UpdateCensusConfigAsync(Facility, It.IsAny<CensusConfigApiModel>(), It.IsAny<CancellationToken>()))
            .Callback<string, CensusConfigApiModel, CancellationToken>((_, model, _) => updated = model)
            .ReturnsAsync(new LinkApiResponse<CensusConfigApiModel> { StatusCode = 200, Body = existing });

        await _gateway.SaveAcquisitionFrequencyAsync(Facility, Frequency);

        updated!.Enabled.Should().BeTrue();
    }
}
