using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

[Trait("Category", "UnitTests")]
public class NhsnOrgIdLookupTests
{
    private const string FacilityId = "17150-hfhs";

    private readonly Mock<ITenantApiService> _tenant = new();

    [Theory]
    [InlineData("17150", "17150")]
    [InlineData(null, FacilityId)]
    [InlineData("", FacilityId)]
    public async Task ResolveAsync_FacilityFound_ReturnsOrgIdElseFacilityId(string? nhsnOrgId, string expected)
    {
        _tenant.Setup(t => t.GetFacilityConfig(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FacilityModel { FacilityId = FacilityId, NhsnOrgId = nhsnOrgId });

        var result = await NhsnOrgIdLookup.ResolveAsync(_tenant.Object, FacilityId, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task ResolveAsync_TenantReturnsNoConfig_ReturnsFacilityId()
    {
        _tenant.Setup(t => t.GetFacilityConfig(FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((FacilityModel)null!);

        var result = await NhsnOrgIdLookup.ResolveAsync(_tenant.Object, FacilityId, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(FacilityId, result);
    }

    [Fact]
    public async Task ResolveAsync_TenantSaysNotFound_ReturnsFacilityId()
    {
        _tenant.Setup(t => t.GetFacilityConfig(FacilityId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TenantFacilityNotFoundException("Facility not found"));

        var result = await NhsnOrgIdLookup.ResolveAsync(_tenant.Object, FacilityId, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(FacilityId, result);
    }

    /// <summary>
    /// Only Tenant's 404 means "no such facility". Any other InvalidOperationException could hide an org id,
    /// and the folder name it would produce is stored, so it has to propagate and be retried.
    /// </summary>
    [Fact]
    public async Task ResolveAsync_OtherInvalidOperation_Throws()
    {
        _tenant.Setup(t => t.GetFacilityConfig(FacilityId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Something else went wrong"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            NhsnOrgIdLookup.ResolveAsync(_tenant.Object, FacilityId, NullLogger.Instance, CancellationToken.None));
    }

    [Fact]
    public async Task ResolveAsync_TenantUnreachable_Throws()
    {
        _tenant.Setup(t => t.GetFacilityConfig(FacilityId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Tenant is down"));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            NhsnOrgIdLookup.ResolveAsync(_tenant.Object, FacilityId, NullLogger.Instance, CancellationToken.None));
    }

    [Fact]
    public async Task ResolveAsync_ForwardsTheCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        _tenant.Setup(t => t.GetFacilityConfig(FacilityId, cts.Token))
            .ReturnsAsync(new FacilityModel { FacilityId = FacilityId, NhsnOrgId = "17150" });

        await NhsnOrgIdLookup.ResolveAsync(_tenant.Object, FacilityId, NullLogger.Instance, cts.Token);

        _tenant.Verify(t => t.GetFacilityConfig(FacilityId, cts.Token), Times.Once);
    }
}
