using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link.Mappers;

namespace UnitTests.NhsnAppBff.Onboarding;

[Trait("Category", "UnitTests")]
public class PatientListConfigurationMapperTests
{
    [Theory]
    [InlineData("Smith, Jane", "Smith", "Jane")]
    [InlineData("Smith,Jane", "Smith", "Jane")]
    [InlineData("  Smith ,  Jane Q  ", "Smith", "Jane Q")]
    [InlineData("Smith, Jane, Jr", "Smith", "Jane, Jr")]
    public void ToCensusPatient_LastCommaFirst_SplitsAtTheFirstComma(string name, string last, string first)
    {
        var patient = PatientListConfigurationMapper.ToCensusPatient(new EhrPatientListPatientWire { Id = "p1", Name = name });

        patient.LastName.Should().Be(last);
        patient.FirstName.Should().Be(first);
        patient.Name.Should().Be(name);
    }

    [Theory]
    [InlineData("Jane Smith", "Smith", "Jane")]
    [InlineData("Jane Q Smith", "Q Smith", "Jane")]
    [InlineData("  Jane   Smith ", "Smith", "Jane")]
    public void ToCensusPatient_NoComma_SplitsAtTheFirstSpaceAsFirstThenLast(string name, string last, string first)
    {
        var patient = PatientListConfigurationMapper.ToCensusPatient(new EhrPatientListPatientWire { Id = "p1", Name = name });

        patient.LastName.Should().Be(last);
        patient.FirstName.Should().Be(first);
    }

    [Fact]
    public void ToCensusPatient_SingleWord_GoesToLastName()
    {
        var patient = PatientListConfigurationMapper.ToCensusPatient(new EhrPatientListPatientWire { Id = "p1", Name = "Madonna" });

        patient.LastName.Should().Be("Madonna");
        patient.FirstName.Should().BeNull();
    }

    [Theory]
    [InlineData("Smith,", "Smith", null)]
    [InlineData("Smith, ", "Smith", null)]
    [InlineData(", Jane", null, "Jane")]
    [InlineData(",", null, null)]
    public void ToCensusPatient_OneSideOfTheCommaEmpty_KeepsTheSideThatHasText(string name, string? last, string? first)
    {
        var patient = PatientListConfigurationMapper.ToCensusPatient(new EhrPatientListPatientWire { Id = "p1", Name = name });

        patient.LastName.Should().Be(last);
        patient.FirstName.Should().Be(first);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ToCensusPatient_NoName_LeavesLastAndFirstNull(string? name)
    {
        var patient = PatientListConfigurationMapper.ToCensusPatient(new EhrPatientListPatientWire { Id = "p1", Name = name });

        patient.LastName.Should().BeNull();
        patient.FirstName.Should().BeNull();
    }

    [Fact]
    public void ToCensusPatients_SkipsPatientsWithoutAnId_AndSplitsTheRest()
    {
        var patients = PatientListConfigurationMapper.ToCensusPatients(new[]
        {
            new EhrPatientListPatientWire { Id = "p1", Name = "Smith, Jane" },
            new EhrPatientListPatientWire { Id = " ", Name = "Doe, John" }
        });

        patients.Should().ContainSingle().Which.LastName.Should().Be("Smith");
    }

    [Fact]
    public void ToCensusPatients_FromAList_SplitsNamesTheSameWay()
    {
        var list = new EhrPatientListWire { Patients = [new EhrPatientListPatientWire { Id = "p1", Name = "Smith, Jane" }] };

        PatientListConfigurationMapper.ToCensusPatients(list).Single().FirstName.Should().Be("Jane");
    }
}
