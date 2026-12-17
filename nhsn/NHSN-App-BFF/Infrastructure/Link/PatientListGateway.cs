using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link.Mappers;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;

// IPatientListGateway over LinkSdk's IDataAcquisitionServiceClient for the FHIR List configuration
// (the six patient list ids), and the patients currently on each list.
internal sealed class PatientListGateway : IPatientListGateway
{
    private const string ServiceName = "DataAcquisition";

    private readonly IDataAcquisitionServiceClient _dataAcquisitionClient;
    private readonly IFhirConfigurationGateway _fhirConfigurationGateway;
    private readonly ILogger<PatientListGateway> _logger;

    public PatientListGateway(
        IDataAcquisitionServiceClient dataAcquisitionClient,
        IFhirConfigurationGateway fhirConfigurationGateway,
        ILogger<PatientListGateway> logger)
    {
        _dataAcquisitionClient = dataAcquisitionClient;
        _fhirConfigurationGateway = fhirConfigurationGateway;
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetConfigurationAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        var wire = await FetchAsync(facilityId, cancellationToken);
        return PatientListConfigurationMapper.ToPatientListIds(wire);
    }

    public async Task SaveConfigurationAsync(string facilityId, IReadOnlyDictionary<string, string> patientListIds, CancellationToken cancellationToken = default)
    {
        await DeleteStaleSftpConfigurationAsync(facilityId, cancellationToken);

        var fhirSection = await _fhirConfigurationGateway.GetAsync(facilityId, cancellationToken);
        if (string.IsNullOrWhiteSpace(fhirSection?.FhirServerBaseUrl))
        {
            throw new InvalidOperationException(
                $"Facility {facilityId} has no FHIR server base URL configured; cannot save the patient list configuration.");
        }

        var existing = await FetchAsync(facilityId, cancellationToken);
        var payload = new PatientListConfigurationPayload
        {
            Id = existing?.Id,
            FacilityId = facilityId,
            FhirBaseServerUrl = fhirSection.FhirServerBaseUrl,
            EHRPatientLists = PatientListConfigurationMapper.ToWireLists(patientListIds)
        };

        if (existing is null)
        {
            var createResponse = await _dataAcquisitionClient.CreateFhirListConfigurationAsync(payload, cancellationToken);
            EnsureConfigurationSaved(createResponse, facilityId);
            _logger.LogInformation("Created FHIR List configuration for facility {FacilityId}.", facilityId.SanitizeForLog());
            return;
        }

        var updateResponse = await _dataAcquisitionClient.UpdateFhirListConfigurationAsync(payload, cancellationToken);
        EnsureConfigurationSaved(updateResponse, facilityId);
        _logger.LogInformation("Updated FHIR List configuration for facility {FacilityId}.", facilityId.SanitizeForLog());
    }

    // A 400 here is Data Acquisition's own model validation rejecting the payload - most often the
    // FHIR Server Base URL, which it checks more strictly than our own onboarding validation does.
    private static void EnsureConfigurationSaved(LinkApiResponse response, string facilityId)
    {
        if (response.StatusCode == StatusCodes.Status400BadRequest)
        {
            var detail = LinkResponseHandler.ProblemDetail(response.RawBody)
                ?? "The patient list configuration is invalid.";
            throw new InvalidFhirConfigurationException(facilityId, "invalidPatientListConfiguration", detail);
        }

        LinkResponseHandler.EnsureSuccess(response, ServiceName, nameof(SaveConfigurationAsync));
    }

    public async Task DeleteConfigurationIfExistsAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        var existing = await FetchAsync(facilityId, cancellationToken);
        if (existing is null)
        {
            return;
        }

        var response = await _dataAcquisitionClient.DeleteFhirListConfigurationAsync(facilityId, cancellationToken);
        LinkResponseHandler.EnsureSuccess(response, ServiceName, nameof(DeleteConfigurationIfExistsAsync));
        _logger.LogInformation("Deleted FHIR List configuration for facility {FacilityId}.", facilityId.SanitizeForLog());
    }

    // Reads only the requested list from the EHR. An unknown key or an unconfigured list answers with
    // no patients rather than an error.
    public async Task<CensusListResult> QueryAsync(string facilityId, string listKey, CancellationToken cancellationToken = default) =>
        await ReadListAsync(facilityId, listKey, cancellationToken)
        ?? new CensusListResult { ListKey = listKey, PatientCount = 0, Patients = [] };

    public async Task<IReadOnlyList<CensusListSummary>> GetListSummariesAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        var response = await _dataAcquisitionClient.GetFhirListSummariesAsync(facilityId, cancellationToken);
        var wire = LinkResponseHandler.OptionalFromRawBody<List<PatientListSummaryWire>>(response, ServiceName, nameof(GetListSummariesAsync));
        return PatientListConfigurationMapper.ToCensusListSummaries(wire);
    }

    public async Task<Paged<CensusPatient>?> GetListPageAsync(string facilityId, string listKey, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        if (!PatientListConfigurationMapper.TryGetStatusAndTimeFrame(listKey, out var status, out var timeFrame))
        {
            return null;
        }

        var response = await _dataAcquisitionClient.GetFhirListPatientsAsync(
            facilityId, status, timeFrame, page, pageSize, all: false, cancellationToken);
        var wire = ReadListPatients(response, facilityId, listKey, nameof(GetListPageAsync));
        if (wire is null)
        {
            return null;
        }

        var patients = PatientListConfigurationMapper.ToCensusPatients(wire.Records);
        return new Paged<CensusPatient>
        {
            Items = patients,
            Page = page,
            PageSize = pageSize,
            TotalCount = (int)(wire.Metadata?.TotalCount ?? patients.Length)
        };
    }

    public async Task<CensusListResult?> ReadListAsync(string facilityId, string listKey, CancellationToken cancellationToken = default)
    {
        if (!PatientListConfigurationMapper.TryGetStatusAndTimeFrame(listKey, out var status, out var timeFrame))
        {
            return null;
        }

        var response = await _dataAcquisitionClient.GetFhirListPatientsAsync(
            facilityId, status, timeFrame, all: true, cancellationToken: cancellationToken);
        var wire = ReadListPatients(response, facilityId, listKey, nameof(ReadListAsync));
        if (wire is null)
        {
            return null;
        }

        var patients = PatientListConfigurationMapper.ToCensusPatients(wire.Records);
        return new CensusListResult { ListKey = listKey, PatientCount = patients.Length, Patients = patients };
    }

    // 404 = the list is not configured (null). 424 = the EHR could not read this list; Data
    // Acquisition's own detail is kept, and the key is known because only one list was asked for.
    private static PatientListPageWire? ReadListPatients(LantanaGroup.Link.Sdk.ApiClient.LinkApiResponse response, string facilityId, string listKey, string operation)
    {
        if (response.StatusCode == StatusCodes.Status424FailedDependency)
        {
            throw new PatientListRetrievalFailedException(
                facilityId,
                LinkResponseHandler.ProblemDetail(response.RawBody) ?? "The patient list could not be read from the EHR.",
                listKey);
        }

        return LinkResponseHandler.OptionalFromRawBody<PatientListPageWire>(response, ServiceName, operation);
    }

    // On a 424, re-throws naming which of the six keys the failing FhirId belongs to, so the caller
    // can blame one field instead of all six.
    public async Task<IReadOnlyList<CensusListResult>> QueryAllAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        PatientListConfigurationWire? wire;
        try
        {
            wire = await FetchAsync(facilityId, cancellationToken, includePatients: true);
        }
        catch (PatientListRetrievalFailedException ex)
        {
            var configuredIds = await GetConfigurationAsync(facilityId, cancellationToken);
            var failingKey = configuredIds
                .FirstOrDefault(pair => ex.Message.Contains(pair.Value, StringComparison.OrdinalIgnoreCase))
                .Key;
            throw new PatientListRetrievalFailedException(facilityId, ex.Message, failingKey);
        }

        return PatientListConfigurationMapper.ToCensusListResults(wire);
    }

    private async Task<PatientListConfigurationWire?> FetchAsync(string facilityId, CancellationToken cancellationToken, bool includePatients = false)
    {
        var response = await _dataAcquisitionClient.GetFhirListConfigurationAsync(facilityId, includePatients, cancellationToken);

        // Only reachable when includePatients is true - Data Acquisition throws this when one of the
        // facility's lists can't be read from the EHR (most often a FhirId that doesn't exist there).
        // Its own detail names the failing FhirId, which the generic LinkServiceException/502 handler
        // would otherwise discard in favor of "DataAcquisition returned 424."
        if (response.StatusCode == StatusCodes.Status424FailedDependency)
        {
            throw new PatientListRetrievalFailedException(
                facilityId,
                LinkResponseHandler.ProblemDetail(response.RawBody)
                    ?? "One of the facility's patient lists could not be read from the EHR.");
        }

        return LinkResponseHandler.OptionalFromRawBody<PatientListConfigurationWire>(response, ServiceName, nameof(GetConfigurationAsync));
    }

    // A facility can only have one census acquisition method in Data Acquisition (sFTP or FHIR
    // List) — creating a FHIR List configuration while a stale sFTP configuration still exists
    // (e.g. the facility switched from Cerner to Epic) fails with EntityAlreadyExistsException.
    private async Task DeleteStaleSftpConfigurationAsync(string facilityId, CancellationToken cancellationToken)
    {
        var response = await _dataAcquisitionClient.GetOrganizationSftpConfigurationAsync(facilityId, cancellationToken);
        var existing = LinkResponseHandler.OptionalFromRawBody<SftpConfigurationIdWire>(response, ServiceName, nameof(SaveConfigurationAsync));
        if (existing?.Id is null)
        {
            return;
        }

        var deleteResponse = await _dataAcquisitionClient.DeleteSftpConfigurationAsync(facilityId, existing.Id, cancellationToken);
        LinkResponseHandler.EnsureSuccess(deleteResponse, ServiceName, nameof(SaveConfigurationAsync));
        _logger.LogInformation("Deleted stale sFTP configuration for facility {FacilityId} before saving its FHIR List configuration.", facilityId.SanitizeForLog());
    }
}

internal sealed record SftpConfigurationIdWire
{
    public string? Id { get; init; }
}
