using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.Validation;

namespace LantanaGroup.Link.Automation.Link.Validation;

/// <summary>
/// Verifies that the Validation service is configured for rubric-primary
/// execution and that persisted rubric results satisfy scenario expectations.
/// This validator does not modify Validation service configuration.
/// </summary>
public sealed class VaasValidator
{
    private const int ResultPageSize = 100;
    private readonly IValidationServiceClient _validationClient;
    private readonly IAutomationOutput _output;

    public VaasValidator(
        IValidationServiceClient validationClient,
        IAutomationOutput output)
    {
        _validationClient = validationClient;
        _output = output;
    }

    /// <summary>
    /// Captures the rubric configuration verified before pipeline execution.
    /// </summary>
    public sealed record RubricConfiguration(
        string RubricId,
        long RubricVersionId,
        string Semver,
        string Mode,
        DateTimeOffset VerifiedAt);

    /// <summary>
    /// Verifies that rubric-primary validation is enabled and that the
    /// configured pipeline rubric has a published version.
    /// </summary>
    public async Task<RubricConfiguration> ValidateConfigurationAsync(
        CancellationToken cancellationToken = default)
    {
        _output.WriteLine(
            "VAAS CONFIGURATION: Verifying rubric-primary configuration.");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var settingsResponse =
                await _validationClient.GetRubricSettingsAsync(
                    cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            if (!settingsResponse.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Unable to retrieve Validation rubric settings. " +
                    $"HTTP {settingsResponse.StatusCode}. " +
                    "Verify Validation service availability and authorization.");
            }

            var settings = settingsResponse.Body?.Data;

            if (settings == null)
            {
                throw new InvalidOperationException(
                    "Validation rubric settings response did not contain " +
                    "configuration data.");
            }

            if (settings.PipelineEnabled != true)
            {
                throw new InvalidOperationException(
                    "Rubric-primary validation is not enabled. " +
                    "Enable VaaS requires the Validation service to be " +
                    "configured with vaas.bridge.enabled=true. " +
                    "Shadow validation alone is not sufficient.");
            }

            var rubricId = settings.PipelineRubricId;

            if (string.IsNullOrWhiteSpace(rubricId))
            {
                throw new InvalidOperationException(
                    "No pipeline rubric is configured. " +
                    "Verify the Validation service's vaas.bridge.rubric-id setting.");
            }

            var rubricResponse =
                await _validationClient.GetRubricAsync(
                    rubricId,
                    cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            if (!rubricResponse.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Unable to retrieve configured rubric '{rubricId}'. " +
                    $"HTTP {rubricResponse.StatusCode}. " +
                    "Verify that the configured rubric exists and is accessible.");
            }

            var rubric = rubricResponse.Body?.Data;

            if (rubric == null)
            {
                throw new InvalidOperationException(
                    $"Rubric '{rubricId}' response did not contain rubric data.");
            }

            if (!string.Equals(
                    rubric.RubricId,
                    rubricId,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Expected rubric '{rubricId}', but the Validation service " +
                    $"returned '{rubric.RubricId}'.");
            }

            // Match the execution engine's version selection behavior.
            // RubricCacheService selects the most recently published version
            // by PublishedAt, not the highest semantic version.
            var publishedVersions = rubric.Versions?
                .Where(version =>
                    string.Equals(
                        version.Status,
                        "PUBLISHED",
                        StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(version => version.PublishedAt)
                .ToList();

            if (publishedVersions == null || publishedVersions.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Configured rubric '{rubricId}' has no published version.");
            }

            var publishedVersion = publishedVersions[0];

            if (publishedVersions.Count > 1 &&
                publishedVersions[1].PublishedAt == publishedVersion.PublishedAt)
            {
                throw new InvalidOperationException(
                    $"Unable to uniquely resolve the most recently published " +
                    $"version for rubric '{rubricId}'.");
            }

            if (string.IsNullOrWhiteSpace(publishedVersion.Semver))
            {
                throw new InvalidOperationException(
                    $"The most recently published version for rubric " +
                    $"'{rubricId}' has no valid semantic version.");
            }

            if (publishedVersion.RubricVersionId is not long versionId ||
                versionId <= 0)
            {
                throw new InvalidOperationException(
                    $"Published version '{publishedVersion.Semver}' " +
                    $"for rubric '{rubricId}' has no valid version ID.");
            }

            var configuration = new RubricConfiguration(
                rubricId,
                versionId,
                publishedVersion.Semver,
                "rubric-primary",
                DateTimeOffset.UtcNow);

            _output.WriteLine(
                $"VAAS CONFIGURATION: Passed. " +
                $"Rubric={configuration.RubricId}, " +
                $"Version={configuration.Semver}, " +
                $"VersionId={configuration.RubricVersionId}, " +
                $"Mode={configuration.Mode}");

            return configuration;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _output.WriteLine(
                $"VAAS CONFIGURATION: Failed. {ex.Message}");

            throw new InvalidOperationException(
                $"VaaS configuration preflight failed: {ex.Message}",
                ex);
        }
    }

    /// <summary>
    /// Retrieves all persisted rubric execution results for a facility
    /// and report using the report-scoped Validation service endpoint.
    /// </summary>
    public async Task<IReadOnlyList<RubricResultSummaryApiModel>> GetReportResultsAsync(
            string facilityId,
            string reportId,
            CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(facilityId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);

        _output.WriteLine(
            $"VAAS RESULTS: Retrieving rubric results for " +
            $"Facility={facilityId}, Report={reportId}.");

        var results = new List<RubricResultSummaryApiModel>();
        var resultIds = new HashSet<long>();

        int? expectedTotalPages = null;
        long? expectedTotalElements = null;
        var page = 0;

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var response =
                    await _validationClient.GetRubricResultsAsync(
                        facilityId,
                        reportId,
                        patientId: null,
                        page: page,
                        size: ResultPageSize,
                        cancellationToken: cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(
                        $"Unable to retrieve rubric results for report " +
                        $"'{reportId}', page {page}. " +
                        $"HTTP {response.StatusCode}. " +
                        "Verify Validation service availability and authorization.");
                }

                var body = response.Body;

                if (body == null || body.Content == null)
                {
                    throw new InvalidOperationException(
                        $"Rubric results response for page {page} " +
                        "did not contain result data.");
                }

                if (body.Page != page ||
                    body.Size != ResultPageSize ||
                    body.TotalPages is not int totalPages ||
                    totalPages < 0 ||
                    body.TotalElements is not long totalElements ||
                    totalElements < 0)
                {
                    throw new InvalidOperationException(
                        $"Rubric results response for page {page} " +
                        "contained invalid pagination metadata.");
                }

                var calculatedTotalPages =
                    totalElements / ResultPageSize +
                    (totalElements % ResultPageSize == 0 ? 0 : 1);

                if (totalPages != calculatedTotalPages)
                {
                    throw new InvalidOperationException(
                        $"Rubric results response for page {page} " +
                        "contained inconsistent pagination totals.");
                }

                if (expectedTotalPages.HasValue &&
                    (expectedTotalPages.Value != totalPages ||
                     expectedTotalElements != totalElements))
                {
                    throw new InvalidOperationException(
                        $"Rubric result pagination totals changed while " +
                        $"retrieving report '{reportId}'.");
                }

                expectedTotalPages = totalPages;
                expectedTotalElements = totalElements;

                var expectedPageCount = Math.Min(
                    ResultPageSize,
                    Math.Max(
                        0L,
                        totalElements - (long)page * ResultPageSize));

                if (body.Content.Count != expectedPageCount)
                {
                    throw new InvalidOperationException(
                        $"Rubric results page {page} contained " +
                        $"{body.Content.Count} result(s), but " +
                        $"{expectedPageCount} were expected.");
                }

                foreach (var result in body.Content)
                {
                    if (result?.ResultId is not long resultId ||
                        resultId <= 0)
                    {
                        throw new InvalidOperationException(
                            $"Rubric results page {page} contained " +
                            "a result without a valid result ID.");
                    }

                    if (!resultIds.Add(resultId))
                    {
                        throw new InvalidOperationException(
                            $"Duplicate rubric result ID '{resultId}' " +
                            $"was returned on page {page}.");
                    }

                    results.Add(result);
                }

                _output.WriteLine(
                    $"VAAS RESULTS: Retrieved page {page}, " +
                    $"Results={body.Content.Count}, " +
                    $"TotalElements={totalElements}, " +
                    $"TotalPages={totalPages}.");

                page++;

                if (page >= totalPages)
                {
                    break;
                }
            }

            if (results.Count != expectedTotalElements)
            {
                throw new InvalidOperationException(
                    $"Retrieved {results.Count} rubric result(s), " +
                    $"but expected {expectedTotalElements}.");
            }

            _output.WriteLine(
                $"VAAS RESULTS: Retrieved {results.Count} rubric " +
                $"result(s) for report '{reportId}'.");

            return results;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _output.WriteLine(
                $"VAAS RESULTS: Retrieval failed. {ex.Message}");

            throw new InvalidOperationException(
                $"VaaS result retrieval failed: {ex.Message}",
                ex);
        }
    }

    /// <summary>
    /// Verifies persisted rubric execution evidence against the expected
    /// patient validation outcomes for a completed report.
    /// </summary>
    public async Task<IReadOnlyList<RubricResultSummaryApiModel>> ValidateReportResultsAsync(
        string facilityId,
        string reportId,
        RubricConfiguration configuration,
        IReadOnlyDictionary<string, bool> expectedPatientOutcomes,
        CancellationToken cancellationToken = default,
        Action<IReadOnlyList<RubricResultSummaryApiModel>>? captureEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(expectedPatientOutcomes);

        _output.WriteLine(
            $"VAAS VALIDATION: Verifying report '{reportId}' " +
            $"against rubric '{configuration.RubricId}', " +
            $"version '{configuration.Semver}'.");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (expectedPatientOutcomes.Count == 0)
            {
                throw new InvalidOperationException(
                    "No patients underwent validation. " +
                    "Rubric execution cannot be verified.");
            }

            var results = await GetReportResultsAsync(
                facilityId,
                reportId,
                cancellationToken);

            captureEvidence?.Invoke(results);

            if (results.Count == 0)
            {
                throw new InvalidOperationException(
                    $"No persisted rubric results were found " +
                    $"for report '{reportId}'.");
            }

            var errors = new List<string>();
            var verifiedPatients = new HashSet<string>(
                StringComparer.Ordinal);

            var requestIds = new HashSet<Guid>();

            foreach (var result in results)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var prefix = $"Result {result.ResultId}";
                var subject = result.Subject;
                var patientId = subject?.PatientId;

                if (!string.Equals(
                        subject?.FacilityId,
                        facilityId,
                        StringComparison.Ordinal))
                {
                    errors.Add(
                        $"{prefix}: Unexpected facility ID " +
                        $"'{subject?.FacilityId}'.");
                }

                if (!string.Equals(
                        subject?.ReportId,
                        reportId,
                        StringComparison.Ordinal))
                {
                    errors.Add(
                        $"{prefix}: Unexpected report ID " +
                        $"'{subject?.ReportId}'.");
                }

                if (!string.Equals(
                        result.RubricId,
                        configuration.RubricId,
                        StringComparison.Ordinal))
                {
                    errors.Add(
                        $"{prefix}: Expected rubric " +
                        $"'{configuration.RubricId}', but found " +
                        $"'{result.RubricId}'.");
                }

                if (result.RubricVersionId !=
                    configuration.RubricVersionId)
                {
                    errors.Add(
                        $"{prefix}: Expected rubric version ID " +
                        $"{configuration.RubricVersionId}, but found " +
                        $"{result.RubricVersionId}.");
                }

                if (result.RequestId is not Guid requestId ||
                    requestId == Guid.Empty)
                {
                    errors.Add(
                        $"{prefix}: Missing or invalid request ID.");
                }
                else if (!requestIds.Add(requestId))
                {
                    errors.Add(
                        $"{prefix}: Duplicate request ID '{requestId}'.");
                }

                if (result.Trace?.RequestedAt is not
                        DateTimeOffset requestedAt ||
                    result.Trace?.CompletedAt is not
                        DateTimeOffset completedAt ||
                    completedAt < requestedAt)
                {
                    errors.Add(
                        $"{prefix}: Missing or invalid execution timestamps.");
                }
                else if (requestedAt < configuration.VerifiedAt.AddSeconds(-5))
                {
                    errors.Add(
                        $"{prefix}: Rubric execution predates the " +
                        "configuration preflight.");
                }
                else if (completedAt > DateTimeOffset.UtcNow.AddSeconds(5))
                {
                    errors.Add(
                        $"{prefix}: Rubric execution completion timestamp " +
                        "is unexpectedly in the future.");
                }

                if (result.HasExecutionErrors != false)
                {
                    errors.Add(
                        $"{prefix}: Rubric execution errors were detected " +
                        "or execution-error evidence was missing.");
                }

                bool? actualOutcome = result.Status switch
                {
                    "ACCEPTABLE" => true,
                    "ACCEPTABLE_WITH_WARNINGS" => true,
                    "INCONCLUSIVE" => true,
                    "UNACCEPTABLE" => false,
                    _ => null
                };

                if (actualOutcome == null)
                {
                    errors.Add(
                        $"{prefix}: Unrecognized rubric status " +
                        $"'{result.Status}'.");
                }

                if (string.IsNullOrWhiteSpace(patientId))
                {
                    errors.Add(
                        $"{prefix}: Missing patient ID.");

                    continue;
                }

                if (!expectedPatientOutcomes.TryGetValue(
                        patientId,
                        out var expectedOutcome))
                {
                    errors.Add(
                        $"{prefix}: Unexpected patient '{patientId}'.");

                    continue;
                }

                verifiedPatients.Add(patientId);

                if (actualOutcome.HasValue &&
                    actualOutcome.Value != expectedOutcome)
                {
                    errors.Add(
                        $"{prefix}: Patient '{patientId}' has rubric " +
                        $"status '{result.Status}', which does not match " +
                        $"the expected validation outcome " +
                        $"'{(expectedOutcome ? "PassedValidation" : "FailedValidation")}'.");
                }
            }

            foreach (var patientId in expectedPatientOutcomes.Keys)
            {
                if (!verifiedPatients.Contains(patientId))
                {
                    errors.Add(
                        $"Missing rubric execution evidence for " +
                        $"patient '{patientId}'.");
                }
            }

            if (errors.Count > 0)
            {
                foreach (var error in errors)
                {
                    _output.WriteLine(
                        $"VAAS VALIDATION: {error}");
                }

                throw new InvalidOperationException(
                    $"Rubric execution verification found " +
                    $"{errors.Count} issue(s). " +
                    string.Join(" ", errors));
            }

            _output.WriteLine(
                $"VAAS VALIDATION: Passed. " +
                $"Rubric={configuration.RubricId}, " +
                $"Version={configuration.Semver}, " +
                $"Mode={configuration.Mode}, " +
                $"Results={results.Count}, " +
                $"Patients={verifiedPatients.Count}/" +
                $"{expectedPatientOutcomes.Count}.");

            return results;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _output.WriteLine(
                $"VAAS VALIDATION: Failed. {ex.Message}");

            throw new InvalidOperationException(
                $"VaaS report validation failed: {ex.Message}",
                ex);
        }
    }
}