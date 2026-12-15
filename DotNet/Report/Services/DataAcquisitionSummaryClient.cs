using System.Net.Http.Headers;
using System.Text.Json;
using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Report.Services;

public interface IDataAcquisitionSummaryClient
{
    /// <summary>
    /// Completed-log summary for one report. Dates are null when no completed log has an execution date.
    /// </summary>
    Task<DataAcquisitionReportSummaryApiModel> GetReportSummaryAsync(Guid reportScheduleId, CancellationToken cancellationToken);

    /// <summary>
    /// Earliest and latest execution dates and the acquired-resource total for one report.
    /// Dates are null when no completed log has an execution date.
    /// </summary>
    Task<DataAcquisitionCompletedAcquisitionApiModel> GetCompletedAcquisitionAsync(Guid reportScheduleId, CancellationToken cancellationToken);
}

/// <summary>
/// Reads data-acquisition totals when a manifest is built. MeasureEval can request another
/// acquisition after the first wave, so the totals have to be read at that moment.
/// </summary>
public class DataAcquisitionSummaryClient : IDataAcquisitionSummaryClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ILogger<DataAcquisitionSummaryClient> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<ServiceRegistry> _serviceRegistry;
    private readonly IOptions<LinkTokenServiceSettings> _linkTokenServiceConfig;
    private readonly IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions> _linkBearerServiceOptions;
    private readonly ICreateSystemToken _createSystemToken;

    public DataAcquisitionSummaryClient(
        ILogger<DataAcquisitionSummaryClient> logger,
        IHttpClientFactory httpClientFactory,
        IOptions<ServiceRegistry> serviceRegistry,
        IOptions<LinkTokenServiceSettings> linkTokenServiceConfig,
        IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions> linkBearerServiceOptions,
        ICreateSystemToken createSystemToken)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _serviceRegistry = serviceRegistry ?? throw new ArgumentNullException(nameof(serviceRegistry));
        _linkTokenServiceConfig = linkTokenServiceConfig ?? throw new ArgumentNullException(nameof(linkTokenServiceConfig));
        _linkBearerServiceOptions = linkBearerServiceOptions ?? throw new ArgumentNullException(nameof(linkBearerServiceOptions));
        _createSystemToken = createSystemToken ?? throw new ArgumentNullException(nameof(createSystemToken));
    }

    /// <summary>
    /// Bounds the manifest's acquisition read. The query is a few seeks for one report, so a hung call
    /// fails this request instead of waiting out the factory client's 100 second default.
    /// </summary>
    public static readonly TimeSpan CompletedAcquisitionTimeout = TimeSpan.FromSeconds(15);

    public Task<DataAcquisitionReportSummaryApiModel> GetReportSummaryAsync(Guid reportScheduleId, CancellationToken cancellationToken)
    {
        return GetAsync<DataAcquisitionReportSummaryApiModel>(
            reportScheduleId,
            $"data-acquisition/acquisition-logs/report/{reportScheduleId:D}/summary",
            timeout: null,
            "summary",
            cancellationToken);
    }

    public Task<DataAcquisitionCompletedAcquisitionApiModel> GetCompletedAcquisitionAsync(Guid reportScheduleId, CancellationToken cancellationToken)
    {
        return GetAsync<DataAcquisitionCompletedAcquisitionApiModel>(
            reportScheduleId,
            $"data-acquisition/acquisition-logs/report/{reportScheduleId:D}/completed-acquisition",
            CompletedAcquisitionTimeout,
            "completed acquisition",
            cancellationToken);
    }

    private async Task<T> GetAsync<T>(
        Guid reportScheduleId,
        string relativePath,
        TimeSpan? timeout,
        string what,
        CancellationToken cancellationToken)
    {
        var baseUrl = _serviceRegistry.Value.DataAcquisitionServiceApiUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw Unavailable(reportScheduleId, what, "the service URL is not configured");
        }

        var allowAnonymous = _linkBearerServiceOptions.Value.AllowAnonymous;
        var signingKey = _linkTokenServiceConfig.Value.SigningKey;
        if (!allowAnonymous && string.IsNullOrEmpty(signingKey))
        {
            throw Unavailable(reportScheduleId, what, "the system token signing key is not configured");
        }

        var httpClient = _httpClientFactory.CreateClient();
        if (timeout is TimeSpan limit)
        {
            httpClient.Timeout = limit;
        }

        if (!allowAnonymous)
        {
            try
            {
                var token = await _createSystemToken.ExecuteAsync(signingKey!, 2);
                httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            catch (Exception ex)
            {
                throw Unavailable(reportScheduleId, what, inner: ex);
            }
        }

        var endpoint = $"{baseUrl.TrimEnd('/')}/{relativePath}";

        HttpResponseMessage response;
        try
        {
            response = await httpClient.GetAsync(endpoint, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw Unavailable(reportScheduleId, what, inner: ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Data acquisition {What} request failed (ReportId = {ReportId}, StatusCode = {StatusCode}).",
                    what,
                    reportScheduleId,
                    (int)response.StatusCode);
                throw Unavailable(reportScheduleId, what, $"status code {(int)response.StatusCode}");
            }

            try
            {
                var json = await response.Content.ReadAsStringAsync(cancellationToken);
                var body = JsonSerializer.Deserialize<T>(json, JsonOptions);
                return body ?? throw Unavailable(reportScheduleId, what, "the response was empty");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DataAcquisitionUnavailableException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw Unavailable(reportScheduleId, what, inner: ex);
            }
        }
    }

    private static DataAcquisitionUnavailableException Unavailable(Guid reportScheduleId, string what, string? reason = null, Exception? inner = null)
    {
        var detail = string.IsNullOrEmpty(reason) ? string.Empty : $" because {reason}";
        return new DataAcquisitionUnavailableException(
            $"Data acquisition {what} could not be retrieved{detail} (ReportId = {reportScheduleId:D}).",
            inner);
    }
}
