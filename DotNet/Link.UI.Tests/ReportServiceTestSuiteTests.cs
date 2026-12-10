using System.Reflection;
using Automation.UI.Services.ApiHealth.Seeding;
using Automation.UI.Services.ApiHealth.TestSuites;
using FluentAssertions;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.Extensions.Options;
using Xunit;
using Task = System.Threading.Tasks.Task;
using StepNames = Automation.UI.Services.ApiHealth.TestSuites.ApiEndPointLibrary.ReportSteps;

namespace Link.UI.Tests;

public class ReportServiceTestSuiteTests
{
    [Fact]
    public void Definitions_list_the_manifest_and_entry_search_routes()
    {
        var definitions = CreateSuite(out _).GetEndpointDefinitions();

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
        var suite = CreateSuite(out var client);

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

        client.ManifestCalls.Should().HaveCount(2);
        client.ManifestCalls.Should().OnlyContain(call => call.Format == ReportManifestFormat.Ndjson && call.Force == false);
        client.ManifestCalls.Select(call => call.Id).Should().Contain("not-a-valid-guid");
        Guid.TryParse(client.ManifestCalls.Select(call => call.Id).Single(id => id != "not-a-valid-guid"), out _).Should().BeTrue();

        client.EntrySearchFacilities.Should().ContainSingle()
            .Which.Should().StartWith("ApiHealth-Report-");
    }

    private static ReportServiceTestSuite CreateSuite(out RecordingReportClient client)
    {
        var proxy = DispatchProxy.Create<IReportServiceClient, RecordingReportClient>();
        client = (RecordingReportClient)(object)proxy;

        return new ReportServiceTestSuite(
            proxy,
            new NullSeed(),
            new UnusedHttp(),
            Options.Create(new ServiceRegistry()));
    }

    public class RecordingReportClient : DispatchProxy
    {
        public List<(string Id, ReportManifestFormat Format, bool Force)> ManifestCalls { get; } = [];

        public List<string?> EntrySearchFacilities { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IReportServiceClient.GetScheduleManifestAsync))
            {
                var id = (string)args![0]!;
                ManifestCalls.Add((id, (ReportManifestFormat)args[1]!, (bool)args[2]!));
                return Task.FromResult(new LinkApiResponse<string>
                {
                    StatusCode = id == "not-a-valid-guid" ? 400 : 404,
                    RequestMethod = "GET"
                });
            }

            if (targetMethod?.Name == nameof(IReportServiceClient.SearchEntriesAsync))
            {
                EntrySearchFacilities.Add(args![0] as string);
                return Task.FromResult(new LinkApiResponse<PagedConfigModel<ReportEntryApiModel>>
                {
                    StatusCode = 200,
                    RequestMethod = "GET"
                });
            }

            return null;
        }
    }

    private sealed class NullSeed : IApiHealthSeedContextAccessor
    {
        public ApiHealthSeedSession? Current { get; set; }
    }

    private sealed class UnusedHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException(name);
    }
}
