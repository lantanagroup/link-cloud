using FluentAssertions;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Terminology;
using Link.UI.Models;
using Link.UI.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Link.UI.Tests;

public class TerminologyListTests
{
    [Fact]
    public async Task Each_table_keeps_its_own_page_and_search()
    {
        using var source = new CancellationTokenSource();
        var client = new SummaryClient
        {
            ValueSetBody = Bundle("ValueSet", Enumerable.Range(1, 12)
                .Select(index => ("vs" + index.ToString("00"), "http://example.org/vs/" + index.ToString("00"), "1"))
                .ToArray()),
            CodeSystemBody = Bundle("CodeSystem",
                ("cs-alpha", "http://example.org/cs/alpha", "1"),
                ("cs-beta", "http://example.org/cs/beta", "2"))
        };
        var page = await Service(client).LoadTerminologyAsync(new TerminologyQuery
        {
            VsPage = 2,
            VsPageSize = 10,
            VsSort = "url",
            CsSearch = "BETA",
            CsPage = 1,
            CsPageSize = 10
        }, source.Token);

        client.ValueSetToken.Should().Be(source.Token);
        client.CodeSystemToken.Should().Be(source.Token);
        page.ValueSetError.Should().BeNull();
        page.CodeSystemError.Should().BeNull();
        page.ValueSetPaging.TotalCount.Should().Be(12);
        page.ValueSetPaging.Page.Should().Be(2);
        page.ValueSets.Select(row => row.Id).Should().Equal("vs11", "vs12");
        page.CodeSystemPaging.TotalCount.Should().Be(1);
        page.CodeSystems.Should().ContainSingle().Which.Id.Should().Be("cs-beta");
        page.ValueSetQuery.Page.Should().Be(2);
        page.CodeSystemQuery.Search.Should().Be("BETA");
    }

    [Fact]
    public async Task A_missing_terminology_service_still_reports_both_lists_as_not_configured()
    {
        var page = await Service(null).LoadTerminologyAsync(new TerminologyQuery { VsPageSize = 80, CsPage = 9 }, CancellationToken.None);

        page.Configured.Should().BeFalse();
        page.ValueSetError.Should().Be(ConfigurationService.TerminologyNotConfigured);
        page.CodeSystemError.Should().Be(ConfigurationService.TerminologyNotConfigured);
        page.ValueSets.Should().BeEmpty();
        page.CodeSystems.Should().BeEmpty();
        page.ValueSetQuery.PageSize.Should().Be(ConfigurationRules.MaxPageSize);
        page.CodeSystemQuery.Page.Should().Be(1);
    }

    [Fact]
    public async Task A_service_failure_keeps_the_existing_error_and_does_not_throw()
    {
        var client = new SummaryClient { ValueSetFailure = new InvalidOperationException("down") };
        var page = await Service(client).LoadTerminologyAsync(null, CancellationToken.None);

        page.ValueSetError.Should().Contain("Terminology service call failed");
        page.ValueSetError.Should().Contain("down");
        page.CodeSystemError.Should().BeNull();
        page.ValueSets.Should().BeEmpty();
        page.CodeSystems.Should().BeEmpty();
    }

    [Fact]
    public async Task Cancellation_is_not_reported_as_a_failed_list()
    {
        var client = new SummaryClient { ValueSetFailure = new OperationCanceledException() };
        var act = () => Service(client).LoadTerminologyAsync(null, CancellationToken.None);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task One_list_failing_does_not_drop_the_other()
    {
        var client = new SummaryClient
        {
            ValueSetStatus = 503,
            ValueSetBody = "unavailable",
            CodeSystemBody = Bundle("CodeSystem",
                ("cs1", "http://example.org/cs/1", "1"),
                ("cs2", "http://example.org/cs/2", "1"))
        };
        var failedBundle = new SummaryClient
        {
            ValueSetBody = "[]",
            CodeSystemBody = Bundle("CodeSystem", ("cs1", "http://example.org/cs/1", "1"))
        };

        var http = await Service(client).LoadTerminologyAsync(new TerminologyQuery { CsPage = 2, CsPageSize = 1 }, CancellationToken.None);
        http.ValueSetError.Should().Contain("HTTP 503");
        http.ValueSets.Should().BeEmpty();
        http.CodeSystemError.Should().BeNull();
        http.CodeSystems.Should().ContainSingle().Which.Id.Should().Be("cs2");
        http.CodeSystemPaging.TotalCount.Should().Be(2);
        http.CodeSystemPaging.Page.Should().Be(2);

        var bundle = await Service(failedBundle).LoadTerminologyAsync(null, CancellationToken.None);
        bundle.ValueSetError.Should().Be("Value sets were not a bundle.");
        bundle.CodeSystems.Should().ContainSingle().Which.Id.Should().Be("cs1");
        bundle.CodeSystemError.Should().BeNull();
    }

    [Fact]
    public void The_terminology_view_pages_and_searches_each_table_on_its_own()
    {
        var view = File.ReadAllText(RepoFile("DotNet/Link.UI/Views/Configuration/Terminology.cshtml"));
        view.Should().Contain("name=\"vsSearch\"");
        view.Should().Contain("name=\"csSearch\"");
        view.Should().Contain("PageKey = \"vsPage\"");
        view.Should().Contain("PageKey = \"csPage\"");
        view.Should().Contain("Value set pages");
        view.Should().Contain("Code system pages");
        view.Should().Contain("ConfigurationRules.PageSizes");
        view.Should().Contain("No value sets found.");
        view.Should().Contain("No code systems found.");
        view.Should().Contain("Model.ValueSetError");
        view.Should().Contain("Model.CodeSystemError");
        CountOf(view, "_BottomPager").Should().Be(2);
        CountOf(view, "lu-search").Should().Be(2);

        var scenarios = File.ReadAllText(RepoFile("DotNet/Link.UI/Views/Automation/Scenarios.cshtml"));
        scenarios.Should().NotContain("_BottomPager");
        scenarios.Should().NotContain("Terminology");
    }

    private static int CountOf(string text, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }

    private static ConfigurationService Service(ITerminologyServiceClient? terminology) =>
        new(
            null,
            null,
            null,
            null,
            terminology,
            null,
            null,
            null,
            Options.Create(new LinkUiFeatureOptions()),
            NullLogger<ConfigurationService>.Instance);

    private static string Bundle(string type, params (string Id, string Url, string Version)[] rows)
    {
        var entries = string.Join(",", rows.Select(row =>
            "{\"resource\":{\"resourceType\":\"" + type + "\",\"id\":\"" + row.Id
            + "\",\"url\":\"" + row.Url + "\",\"version\":\"" + row.Version + "\"}}"));
        return "{\"resourceType\":\"Bundle\",\"entry\":[" + entries + "]}";
    }

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "link-cloud.sln")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private sealed class SummaryClient : ITerminologyServiceClient
    {
        public string? ValueSetBody { get; init; }
        public int ValueSetStatus { get; init; } = 200;
        public string? CodeSystemBody { get; init; } = "{\"resourceType\":\"Bundle\",\"entry\":[]}";
        public int CodeSystemStatus { get; init; } = 200;
        public Exception? ValueSetFailure { get; init; }
        public Exception? CodeSystemFailure { get; init; }
        public CancellationToken ValueSetToken { get; private set; }
        public CancellationToken CodeSystemToken { get; private set; }

        public Task<LinkApiResponse<string>> GetValueSetSummariesAsync(CancellationToken cancellationToken = default)
        {
            ValueSetToken = cancellationToken;
            if (ValueSetFailure is not null)
                return Task.FromException<LinkApiResponse<string>>(ValueSetFailure);
            return Task.FromResult(new LinkApiResponse<string>
            {
                StatusCode = ValueSetStatus,
                Body = ValueSetBody,
                RawBody = ValueSetBody
            });
        }

        public Task<LinkApiResponse<string>> GetCodeSystemSummariesAsync(CancellationToken cancellationToken = default)
        {
            CodeSystemToken = cancellationToken;
            if (CodeSystemFailure is not null)
                return Task.FromException<LinkApiResponse<string>>(CodeSystemFailure);
            return Task.FromResult(new LinkApiResponse<string>
            {
                StatusCode = CodeSystemStatus,
                Body = CodeSystemBody,
                RawBody = CodeSystemBody
            });
        }

        public Task<LinkApiResponse<PagedConfigModel<TerminologyCodeModel>>> SearchCodesAsync(
            string? search = null,
            string? codeSystem = null,
            string? valueSet = null,
            string? version = null,
            bool excludeInactive = false,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<LinkApiResponse<string>> ExpandValueSetAsync(string? id = null, string? url = null, string? date = null, int? count = null, int? offset = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<LinkApiResponse<string>> GetValueSetsAsync(string? url = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<LinkApiResponse<string>> LookupCodeInCodeSystemAsync(string? system = null, string? code = null, string? version = null, string? id = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<LinkApiResponse<string>> LookupCodeInCodeSystemWithParametersAsync(string parametersJson, string? system = null, string? code = null, string? version = null, string? id = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
