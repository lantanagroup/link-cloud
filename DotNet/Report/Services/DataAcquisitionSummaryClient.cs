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
}

/// <summary>
/// Reads the existing data-acquisition report summary at manifest time. MeasureEval can request another
/// acquisition after the first wave, so the summary has to be read when the manifest is built.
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

    public async Task<DataAcquisitionReportSummaryApiModel> GetReportSummaryAsync(Guid reportScheduleId, CancellationToken cancellationToken)
    {
        var baseUrl = _serviceRegistry.Value.DataAcquisitionServiceApiUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw Unavailable(reportScheduleId, "the service URL is not configured");
        }

        var allowAnonymous = _linkBearerServiceOptions.Value.AllowAnonymous;
        var signingKey = _linkTokenServiceConfig.Value.SigningKey;
        if (!allowAnonymous && string.IsNullOrEmpty(signingKey))
        {
            throw Unavailable(reportScheduleId, "the system token signing key is not configured");
        }

        var httpClient = _httpClientFactory.CreateClient();
        if (!allowAnonymous)
        {
            try
            {
                var token = await _createSystemToken.ExecuteAsync(signingKey!, 2);
                httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            catch (Exception ex)
            {
                throw Unavailable(reportScheduleId, inner: ex);
            }
        }

        var endpoint = $"{baseUrl.TrimEnd('/')}/data-acquisition/acquisition-logs/report/{reportScheduleId:D}/summary";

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
            throw Unavailable(reportScheduleId, inner: ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Data acquisition summary request failed (ReportId = {ReportId}, StatusCode = {StatusCode}).",
                    reportScheduleId,
                    (int)response.StatusCode);
                throw Unavailable(reportScheduleId, $"status code {(int)response.StatusCode}");
            }

            try
            {
                var json = await response.Content.ReadAsStringAsync(cancellationToken);
                var summary = JsonSerializer.Deserialize<DataAcquisitionReportSummaryApiModel>(json, JsonOptions);
                return summary ?? throw Unavailable(reportScheduleId, "the response was empty");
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
                throw Unavailable(reportScheduleId, inner: ex);
            }
        }
    }

    private static DataAcquisitionUnavailableException Unavailable(Guid reportScheduleId, string? reason = null, Exception? inner = null)
    {
        var detail = string.IsNullOrEmpty(reason) ? string.Empty : $" because {reason}";
        return new DataAcquisitionUnavailableException(
            $"Data acquisition summary could not be retrieved{detail} (ReportId = {reportScheduleId:D}).",
            inner);
    }
}
