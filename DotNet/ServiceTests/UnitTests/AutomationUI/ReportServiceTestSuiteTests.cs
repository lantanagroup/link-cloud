using Automation.UI.Services.ApiHealth.Seeding;
using Automation.UI.Services.ApiHealth.TestSuites;
using FluentAssertions;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.Extensions.Options;
using Moq;
using Task = System.Threading.Tasks.Task;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;
using StepNames = Automation.UI.Services.ApiHealth.TestSuites.ApiEndPointLibrary.ReportSteps;

namespace UnitTests.AutomationUI;

[Trait("Category", "UnitTests")]
public class ReportServiceTestSuiteTests
{
    [Fact]
    public void Definitions_list_the_manifest_and_entry_search_routes()
    {
        var definitions = CreateSuite().GetEndpointDefinitions();

        definitions.Select(item => item.EndpointName).Should().OnlyHaveUniqueItems();

        var manifestNotFound = definitions.Should().ContainSingle(item => item.EndpointName == StepNames.ManifestGet404).Subject;
        manifestNotFound.GroupName.Should().Be("GET /api/schedules/{id}/manifest");
        manifestNotFound.AlwaysSkipReason.Should().BeNull();

        var manifestBadGuid = definitions.Should().ContainSingle(item => item.EndpointName == StepNames.ManifestGet400BadGuid).Subject;
        manifestBadGuid.GroupName.Should().Be("GET /api/schedules/{id}/manifest");
        manifestBadGuid.AlwaysSkipReason.Should().BeNull();

        var entrySearch = definitions.Should().ContainSingle(item => item.EndpointName == StepNames.SearchEntries200).Subject;
        entrySearch.GroupName.Should().Be("GET /api/entries/search");
        entrySearch.AlwaysSkipReason.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteAsync_treats_a_missing_schedule_manifest_as_reachable()
    {
        var client = new Mock<IReportServiceClient>();
        var suite = CreateSuite(client);

        var results = await suite.ExecuteAsync();

        var notFound = results.Should().ContainSingle(item => item.EndpointName == StepNames.ManifestGet404).Subject;
        notFound.Skipped.Should().BeFalse();
        notFound.Passed.Should().BeTrue(notFound.ErrorMessage);
        notFound.ExpectedStatusCode.Should().Be(404);
        notFound.ActualStatusCode.Should().Be(404);

        var badGuid = results.Should().ContainSingle(item => item.EndpointName == StepNames.ManifestGet400BadGuid).Subject;
        badGuid.Skipped.Should().BeFalse();
        badGuid.Passed.Should().BeTrue(badGuid.ErrorMessage);
        badGuid.ExpectedStatusCode.Should().Be(400);
        badGuid.ActualStatusCode.Should().Be(400);

        var entrySearch = results.Should().ContainSingle(item => item.EndpointName == StepNames.SearchEntries200).Subject;
        entrySearch.Skipped.Should().BeFalse();
        entrySearch.Passed.Should().BeTrue(entrySearch.ErrorMessage);
        entrySearch.ExpectedStatusCode.Should().Be(200);
        entrySearch.ActualStatusCode.Should().Be(200);

        var manifestCalls = client.Invocations
            .Where(item => item.Method.Name == nameof(IReportServiceClient.GetScheduleManifestAsync))
            .Select(item => item.Arguments)
            .ToList();
        manifestCalls.Should().HaveCount(2);
        manifestCalls.Should().OnlyContain(args =>
            Equals(args[1], ReportManifestFormat.Ndjson) && Equals(args[2], false));
        manifestCalls.Select(args => (string)args[0]!).Should().Contain("not-a-valid-guid");
        Guid.TryParse(
            manifestCalls.Select(args => (string)args[0]!).Single(id => id != "not-a-valid-guid"),
            out _).Should().BeTrue();

        var search = client.Invocations
            .Should().ContainSingle(item => item.Method.Name == nameof(IReportServiceClient.SearchEntriesAsync))
            .Subject;
        search.Arguments[0].Should().BeOfType<string>().Which.Should().StartWith("ApiHealth-Report-");
        search.Arguments[1].Should().BeNull();
        search.Arguments[2].Should().BeNull();
        search.Arguments[5].Should().Be(10);
        search.Arguments[6].Should().Be(1);
    }

    private static ReportServiceTestSuite CreateSuite(Mock<IReportServiceClient>? client = null)
    {
        client ??= new Mock<IReportServiceClient>();
        client
            .Setup(item => item.GetScheduleManifestAsync(
                It.IsAny<string>(),
                It.IsAny<ReportManifestFormat>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns((string id, ReportManifestFormat _, bool _, CancellationToken _) =>
                Task.FromResult(new LinkApiResponse<string>
                {
                    StatusCode = id == "not-a-valid-guid" ? 400 : 404,
                    RequestMethod = "GET"
                }));
        client
            .Setup(item => item.SearchEntriesAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<SortOrder?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<IReadOnlyList<PatientReportingStatus>?>()))
            .ReturnsAsync(new LinkApiResponse<PagedConfigModel<ReportEntryApiModel>>
            {
                StatusCode = 200,
                RequestMethod = "GET"
            });

        return new ReportServiceTestSuite(
            client.Object,
            new Mock<IApiHealthSeedContextAccessor>().Object,
            new Mock<IHttpClientFactory>().Object,
            Options.Create(new ServiceRegistry()));
    }
}
