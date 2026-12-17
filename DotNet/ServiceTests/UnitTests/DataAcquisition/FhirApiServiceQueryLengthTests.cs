using System.Net;
using System.Text;
using DataAcquisition.Domain.Application.Models;
using Hl7.Fhir.Rest;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Interfaces;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Configuration;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi.Commands;
using LantanaGroup.Link.DataAcquisition.Domain.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Settings;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Medallion.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using FhirQueryType = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.FhirQueryType;
using ResourceType = Hl7.Fhir.Model.ResourceType;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.DataAcquisition;

/// <summary>
/// Runs searches through the real FHIR client against a fake server that, like the EHR web servers seen in
/// production, answers 404 to a query string longer than 2,048 characters.
/// See dev-docs/data-acquisition-id-batching.md.
/// </summary>
[Trait("Category", "UnitTests")]
public class FhirApiServiceQueryLengthTests
{
    private const int ServerQueryStringLimit = 2048;

    [Fact]
    public async Task ExecuteSearch_ReferenceGetWithLongIds_FetchesEveryIdWithinTheLimit()
    {
        var ids = EpicLikeIds(100);
        var server = new LengthLimitedFhirServer();
        var service = CreateService(server);

        var result = await service.ExecuteSearch(CreateLog(),
                                                 ReferenceQuery(ids, FhirQueryType.Search),
                                                 QueryConfiguration(),
                                                 ResourceType.Medication);

        Assert.Equal(ids.Select(id => $"Medication/{id}").Order(), result.Order());
        Assert.True(server.Requests.Count >= 3);
        Assert.All(server.Requests, request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.True(request.QueryLength <= ServerQueryStringLimit, $"Query string was {request.QueryLength}");
        });
    }

    [Fact]
    public async Task ExecuteSearch_ReferenceSearchPost_SendsAllIdsInOneRequest()
    {
        var ids = EpicLikeIds(100);
        var server = new LengthLimitedFhirServer();
        var service = CreateService(server);

        var result = await service.ExecuteSearch(CreateLog(),
                                                 ReferenceQuery(ids, FhirQueryType.SearchPost),
                                                 QueryConfiguration(),
                                                 ResourceType.Medication);

        Assert.Equal(100, result.Count);
        var request = Assert.Single(server.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
    }

    [Fact]
    public async Task ExecuteSearch_ParameterGetWithLongEncounterList_StaysWithinTheLimit()
    {
        var encounters = EpicLikeIds(80)
            .Select(id => $"Encounter/{id}")
            .ToList();
        var server = new LengthLimitedFhirServer();
        var service = CreateService(server);
        var query = new FhirQueryModel
        {
            IsReference = false,
            QueryType = FhirQueryType.Search,
            ResourceTypes = [ResourceType.Observation],
            QueryParameters = ["patient=Patient/p-1", $"encounter={string.Join(',', encounters)}"],
            ResourceReferenceTypes = []
        };

        await service.ExecuteSearch(CreateLog(), query, QueryConfiguration(), ResourceType.Observation);

        Assert.True(server.Requests.Count > 1);
        Assert.All(server.Requests, request => Assert.True(request.QueryLength <= ServerQueryStringLimit));
        var sentEncounters = server.Requests
            .SelectMany(request => request.Values("encounter"))
            .ToList();
        Assert.Equal(encounters, sentEncounters);
    }

    [Fact]
    public async Task ExecuteSearch_ServerAnswers404_ThrowsOutcomeMarkedAsSearch()
    {
        var server = new LengthLimitedFhirServer { AlwaysNotFound = true };
        var service = CreateService(server);
        var log = CreateLog();

        var ex = await Assert.ThrowsAsync<OpOutcomeException>(() =>
            service.ExecuteSearch(log,
                                  ReferenceQuery(EpicLikeIds(5), FhirQueryType.Search),
                                  QueryConfiguration(),
                                  ResourceType.Medication));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        Assert.True(ex.IsSearch);
        Assert.Contains(log.Notes!, note => note.Contains("HTTP NotFound returned for Search operation"));
    }

    [Fact]
    public async Task ExecuteSearch_LowerConfiguredLimit_IsUsed()
    {
        var server = new LengthLimitedFhirServer();
        var service = CreateService(server, new FhirSearchSettings { MaxQueryStringLength = 1000 });

        await service.ExecuteSearch(CreateLog(),
                                    ReferenceQuery(EpicLikeIds(100), FhirQueryType.Search),
                                    QueryConfiguration(),
                                    ResourceType.Medication);

        Assert.All(server.Requests, request => Assert.True(request.QueryLength <= 1000));
    }

    private static List<string> EpicLikeIds(int count) => Enumerable
        .Range(1, count)
        .Select(i => $"e{i:D4}".PadRight(45, 'A'))
        .ToList();

    private static FhirQueryModel ReferenceQuery(List<string> ids, FhirQueryType queryType) => new()
    {
        IsReference = true,
        QueryType = queryType,
        Paged = 100,
        ResourceTypes = [ResourceType.Medication],
        IdQueryParameterValues = ids,
        ResourceReferenceTypes = []
    };

    private static DataAcquisitionLogModel CreateLog() => new()
    {
        Id = 1,
        FacilityId = "fac-1",
        CorrelationId = "corr-1",
        ScheduledReport = new ScheduledReport(),
        ReportableEvent = ReportableEvent.Adhoc,
        Notes = []
    };

    private static FhirQueryConfigurationModel QueryConfiguration() => new()
    {
        FacilityId = "fac-1",
        FhirServerBaseUrl = "http://fhir.test",
        MaxConcurrentRequests = 1,
        Authentication = null
    };

    private static FhirApiService CreateService(LengthLimitedFhirServer server, FhirSearchSettings? settings = null)
    {
        var locationMappingService = new Mock<ILocationMappingService>();
        locationMappingService
            .Setup(x => x.FilterResourcesByEncounterMappingAsync(It.IsAny<string>(),
                                                                 It.IsAny<IReadOnlyCollection<Resource>>(),
                                                                 It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyCollection<Resource> resources, CancellationToken _) =>
                resources.ToList());
        locationMappingService
            .Setup(x => x.UpdateResourceMappingsAsync(It.IsAny<string>(),
                                                      It.IsAny<IReadOnlyCollection<Resource>>(),
                                                      It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        return new FhirApiService(new Mock<IReferenceResourcesManager>().Object,
                                  new Mock<IReferenceResourcesQueries>().Object,
                                  new TestableSearchFhirCommand(server),
                                  new Mock<IReadFhirCommand>().Object,
                                  NullLogger<FhirApiService>.Instance,
                                  new Mock<IResourceCache>().Object,
                                  locationMappingService.Object,
                                  Options.Create(settings ?? new FhirSearchSettings()));
    }

    private static IDistributedSemaphoreProvider CreateSemaphoreProvider()
    {
        var semaphore = new Mock<IDistributedSemaphore>();
        semaphore
            .Setup(s => s.AcquireAsync(It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Returns(() => new ValueTask<IDistributedSynchronizationHandle>(
                new Mock<IDistributedSynchronizationHandle>().Object));
        var provider = new Mock<IDistributedSemaphoreProvider>();
        provider
            .Setup(p => p.CreateSemaphore(It.IsAny<string>(), It.IsAny<int>()))
            .Returns(semaphore.Object);
        return provider.Object;
    }

    private sealed record RecordedRequest(HttpMethod Method, string Query, Dictionary<string, string> Form)
    {
        public int QueryLength => Query.Length;

        public IEnumerable<string> Values(string name)
        {
            var source = Method == HttpMethod.Post ? Form : ParseQuery(Query);
            return source.TryGetValue(name, out var value) ? value.Split(',') : [];
        }

        public static Dictionary<string, string> ParseQuery(string query) => query
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]),
                          pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1]) : "");
    }

    /// <summary>
    /// Answers a search with one resource for each id in <c>_id</c>, or 404 with an HTML page when the query
    /// string is longer than 2,048 characters, the way a web server in front of the EHR does.
    /// </summary>
    private sealed class LengthLimitedFhirServer : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        public bool AlwaysNotFound { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
                                                                     CancellationToken cancellationToken)
        {
            var query = request.RequestUri!.GetComponents(UriComponents.Query, UriFormat.UriEscaped);
            var form = new Dictionary<string, string>();
            if (request.Method == HttpMethod.Post && request.Content != null)
            {
                form = RecordedRequest.ParseQuery(await request.Content.ReadAsStringAsync(cancellationToken));
            }

            var recorded = new RecordedRequest(request.Method, query, form);
            Requests.Add(recorded);

            if (AlwaysNotFound || query.Length > ServerQueryStringLimit)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent("<html><body>404 - Not Found</body></html>", Encoding.UTF8, "text/html")
                };
            }

            var resourceType = request.RequestUri.Segments
                .Select(segment => segment.Trim('/'))
                .First(segment => segment.Length > 0);
            var entries = recorded
                .Values("_id")
                .Select(id => $$$"""{"resource":{"resourceType":"{{{resourceType}}}","id":"{{{id}}}"}}""");
            var bundle = $$$"""{"resourceType":"Bundle","type":"searchset","entry":[{{{string.Join(',', entries)}}}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(bundle, Encoding.UTF8, "application/fhir+json")
            };
        }
    }

    private sealed class TestableSearchFhirCommand : SearchFhirCommand
    {
        private readonly HttpMessageHandler _handler;

        public TestableSearchFhirCommand(HttpMessageHandler handler)
            : base(NullLogger<SearchFhirCommand>.Instance,
                   new HttpClient(),
                   Mock.Of<IDataAcquisitionServiceMetrics>(),
                   CreateSemaphoreProvider(),
                   Options.Create(new DistributedLockSettings()),
                   Mock.Of<IAuthenticationRetrievalService>(),
                   CreateTelemetrySettings(),
                   Mock.Of<IFacilityHostGuard>())
        {
            _handler = handler;
        }

        protected override HttpMessageHandler CreateInnerHttpMessageHandler() => _handler;

        private static IOptionsMonitor<TelemetrySettings> CreateTelemetrySettings()
        {
            var settings = new Mock<IOptionsMonitor<TelemetrySettings>>();
            settings
                .Setup(s => s.CurrentValue)
                .Returns(new TelemetrySettings());
            return settings.Object;
        }
    }
}
