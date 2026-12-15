using LantanaGroup.Link.Tenant.Controllers;
using Xunit;

namespace UnitTests.Tenant;

[Trait("Category", "UnitTests")]
public class FacilityPageSizeTests
{
    [Theory]
    [InlineData(0, 10)]
    [InlineData(-4, 10)]
    [InlineData(10, 10)]
    [InlineData(5, 5)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(int.MaxValue, 100)]
    public void Clamp_UsesTheDefaultForAMissingSize_AndCapsALargeSize(int requested, int expected)
    {
        Assert.Equal(expected, FacilityPageSize.Clamp(requested));
    }
}
