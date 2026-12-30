using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link.Mappers;
using Microsoft.Extensions.Caching.Memory;

namespace UnitTests.NhsnAppBff.PatientsOfInterest;

[Trait("Category", "UnitTests")]
public class FacilityMemoryCacheTests
{
    private readonly MemoryCache _memory = new(new MemoryCacheOptions());

    private FacilityMemoryCache<string> Cache(string prefix = "k") => new(_memory, prefix, 5);

    [Fact]
    public void Get_ReturnsWhatSetStored_PerFacility()
    {
        var cache = Cache();
        cache.Set("F1", "one");

        cache.Get("F1").Should().Be("one");
        cache.Get("F2").Should().BeNull();
    }

    [Fact]
    public void Evict_DropsOnlyThatFacility()
    {
        var cache = Cache();
        cache.Set("F1", "one");
        cache.Set("F2", "two");

        cache.Evict("F1");

        cache.Get("F1").Should().BeNull();
        cache.Get("F2").Should().Be("two");
    }

    [Fact]
    public void DifferentPrefixes_DoNotShareEntries()
    {
        Cache("a").Set("F1", "one");

        Cache("b").Get("F1").Should().BeNull();
    }
}

[Trait("Category", "UnitTests")]
public class PatientListConfigurationMapperCensusPatientTests
{
    [Fact]
    public void ToCensusPatient_LastCommaFirst_SplitsTheNameAndKeepsTheAdmitDate()
    {
        var admit = new DateTime(2026, 1, 1, 8, 0, 0);

        var patient = PatientListConfigurationMapper.ToCensusPatient("p1", "DOE, JANE", admit);

        patient.LastName.Should().Be("DOE");
        patient.FirstName.Should().Be("JANE");
        patient.AdmitDate.Should().Be(admit);
    }

    [Fact]
    public void ToCensusPatient_NoName_LeavesTheNamePartsEmpty()
    {
        var patient = PatientListConfigurationMapper.ToCensusPatient("p1", null);

        patient.LastName.Should().BeNull();
        patient.AdmitDate.Should().BeNull();
    }
}
