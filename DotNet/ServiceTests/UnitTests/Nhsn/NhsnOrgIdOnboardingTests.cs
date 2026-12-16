using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.DMRP;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Nhsn;

[Trait("Category", "UnitTests")]
public class NhsnOrgIdOnboardingTests
{
    private const string Claim = "17150";

    private readonly Mock<IFacilityServiceClient> _tenant = new();

    // DMRP reports itself off, so an update keeps the overlaid schedule (FacilityGateway.SaveAsync).
    private readonly Mock<IDmrpServiceClient> _dmrp = new();

    public NhsnOrgIdOnboardingTests()
    {
        _dmrp.Setup(d => d.GetDmrpStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<DmrpStatusModel> { StatusCode = 200, Body = new DmrpStatusModel() });
    }

    [Theory]
    [InlineData("17150", "17150")]
    [InlineData("01234", "01234")]
    [InlineData("1715", null)]
    [InlineData("17150-hfhs", null)]
    [InlineData("3f2b6c1e-0d4a-4c1b-9a51-8e2f7d6c5b4a", null)]
    [InlineData(null, null)]
    public void ToNhsnOrgId_FacilityClaim_ReturnsTheClaimOnlyWhenItIsFiveDigits(string? claim, string? expected)
    {
        Assert.Equal(expected, NhsnOrgIdClaim.ToNhsnOrgId(claim));
    }

    [Fact]
    public async Task SaveAsync_NewFacility_CreatesItWithTheOrgId()
    {
        FacilityModel? created = null;
        _tenant.Setup(t => t.GetAsync(Claim, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<FacilityModel> { StatusCode = 404 });
        _tenant.Setup(t => t.CreateAsync(It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()))
            .Callback<FacilityModel, CancellationToken>((model, _) => created = model)
            .ReturnsAsync(new LinkApiResponse<FacilityModel> { StatusCode = 201, Body = new FacilityModel() });

        await CreateGateway().SaveAsync(new FacilityInfo { FacilityId = Claim, NhsnOrgId = Claim, TimeZone = "America/Chicago" });

        Assert.NotNull(created);
        Assert.Equal(Claim, created.FacilityId);
        Assert.Equal(Claim, created.NhsnOrgId);
    }

    [Theory]
    [InlineData("17150", null, "17150")]
    [InlineData(null, "17150", "17150")]
    [InlineData("01234", "17150", "01234")]
    public async Task SaveAsync_ExistingFacility_SetsTheOrgIdOnlyWhenOneIsGiven(string? desired,
                                                                                string? stored,
                                                                                string expected)
    {
        FacilityModel? updated = null;
        _tenant.Setup(t => t.GetAsync(Claim, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<FacilityModel>
            {
                StatusCode = 200,
                Body = new FacilityModel { FacilityId = Claim, NhsnOrgId = stored, TimeZone = "America/Chicago" }
            });
        _tenant.Setup(t => t.UpdateAsync(Claim, It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()))
            .Callback<string, FacilityModel, CancellationToken>((_, model, _) => updated = model)
            .ReturnsAsync(new LinkApiResponse<FacilityModel> { StatusCode = 200, Body = new FacilityModel() });

        await CreateGateway().SaveAsync(new FacilityInfo { FacilityId = Claim, NhsnOrgId = desired });

        Assert.NotNull(updated);
        Assert.Equal(expected, updated.NhsnOrgId);
    }

    [Fact]
    public async Task GetAsync_ReturnsTheStoredOrgId()
    {
        _tenant.Setup(t => t.GetAsync(Claim, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<FacilityModel>
            {
                StatusCode = 200,
                Body = new FacilityModel { FacilityId = Claim, NhsnOrgId = Claim }
            });

        var facility = await CreateGateway().GetAsync(Claim);

        Assert.Equal(Claim, facility!.NhsnOrgId);
    }

    private FacilityGateway CreateGateway()
    {
        return new FacilityGateway(_tenant.Object, _dmrp.Object, NullLogger<FacilityGateway>.Instance);
    }
}
