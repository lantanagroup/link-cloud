using LantanaGroup.Link.Shared.Application.Utilities;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class NhsnOrgIdResolverTests
{
    [Theory]
    [InlineData("17150", "17150-hfhs", "17150")]
    [InlineData(" 01234 ", "3f2b6c1e-0d4a-4c1b-9a51-8e2f7d6c5b4a", "01234")]
    [InlineData(null, "17150-hfhs", "17150-hfhs")]
    [InlineData("", "17150-hfhs", "17150-hfhs")]
    [InlineData("   ", "17150", "17150")]
    public void Resolve_OrgIdSetOrNot_ReturnsOrgIdElseFacilityId(string? nhsnOrgId,
                                                                 string facilityId,
                                                                 string expected)
    {
        Assert.Equal(expected, NhsnOrgIdResolver.Resolve(nhsnOrgId, facilityId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Resolve_NoFacilityId_ThrowsArgumentException(string? facilityId)
    {
        Assert.ThrowsAny<ArgumentException>(() => NhsnOrgIdResolver.Resolve("17150", facilityId!));
    }
}
