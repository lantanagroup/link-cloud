using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Terminology;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff;

[Trait("Category", "UnitTests")]
public class ReferenceDataServiceEncounterSearchTests
{
    private const string CptUrl = "http://www.ama-assn.org/go/cpt";

    [Theory]
    [InlineData("Cpt 992", "992")]
    [InlineData("CPT office visit", "office visit")]
    [InlineData("Cpt 99", null)]
    public async Task SearchStartingWithASystemLabel_ReadsThatSystemOnly(string search, string? expectedText)
    {
        var terminology = new Mock<ITerminologyServiceClient>();
        terminology.SetReturnsDefault(Task.FromResult(new LinkApiResponse<PagedConfigModel<TerminologyCodeModel>>
        {
            StatusCode = 200,
            Body = new PagedConfigModel<TerminologyCodeModel>([], new PaginationMetadata(10, 1, 0))
        }));
        var settings = new EncounterCodeSettings
        {
            CodeSystemUrls = new() { ["CPT"] = CptUrl, ["SNOMED"] = "http://snomed.info/sct" }
        };
        var service = new ReferenceDataService(
            Mock.Of<INormalizationServiceClient>(), terminology.Object, Options.Create(settings), NullLogger<ReferenceDataService>.Instance);

        await service.GetEncounterCodePageAsync(search, null, 1);

        var call = Assert.Single(terminology.Invocations);
        Assert.Equal(expectedText, call.Arguments[0]);
        Assert.Equal(CptUrl, call.Arguments[1]);
    }
}
