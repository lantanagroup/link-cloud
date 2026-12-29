using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link.Mappers;

namespace UnitTests.NhsnAppBff.Onboarding;

// The census list keys are strings on the BFF and the CensusListKey union in the UI. The same list,
// in the same order, is asserted by the UI's steps/poi/validate.test.ts (CENSUS_LIST_KEYS), so a key
// added on one side only fails a test.
[Trait("Category", "UnitTests")]
public class CensusListKeysTests
{
    private static readonly string[] UiCensusListKeys =
        ["admit-lt-24", "admit-24-to-48", "admit-gt-48", "discharge-lt-24", "discharge-24-to-48", "discharge-gt-48"];

    [Fact]
    public void All_MatchesTheUiUnion_InSlotOrder()
    {
        CensusListKeys.All.Should().Equal(UiCensusListKeys);
    }

    [Fact]
    public void EpicProfile_UsesEveryKey()
    {
        VendorProfileCatalog.Find(EhrVendor.Epic)!.PatientListKeys.Should().Equal(CensusListKeys.All);
    }

    [Fact]
    public void Mapper_KnowsTheDataAcquisitionListForEveryKey()
    {
        PatientListConfigurationMapper.ToWireLists(CensusListKeys.All.ToDictionary(key => key, key => $"id-{key}"))
            .Should().HaveCount(CensusListKeys.All.Count);
    }
}
