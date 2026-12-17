using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

// The census pull returns every list's summary to the browser, so Data Acquisition's own error text
// must stay on the server.
[Trait("Category", "UnitTests")]
public class CensusListSummaryTests
{
    [Fact]
    public void Serialize_ListWithDownstreamError_LeavesTheErrorOut()
    {
        var summary = new CensusListSummary
        {
            ListKey = "admit-lt-24",
            Found = false,
            Error = "List 123 not found at http://internal-fhir:8080/fhir"
        };

        var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.Should().NotContain("internal-fhir").And.NotContain("\"error\"");
        json.Should().Contain("\"listKey\":\"admit-lt-24\"").And.Contain("\"found\":false");
    }
}
