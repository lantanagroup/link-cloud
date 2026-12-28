using System.Runtime.Serialization;
using Automation.UI.Models;
using Automation.UI.Services.Persistence;
using Automation.UI.Services;
using Hl7.Fhir.Model;
using LantanaGroup.Automation;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Link.UI.Controllers;

[Route("Automation/Scenarios/[action]")]
public class ScenariosController : Controller
{
    private readonly LinkAutomationEngineStatus _engine;
    private readonly IServiceProvider _services;
    private readonly ILogger<ScenariosController> logger;

    private IScenarioStore scenarioStore = null!;
    private IQueryPlanTemplateStore queryPlanTemplateStore = null!;
    private INormalizationStore normalizationStore = null!;
    private IOrganizationResourceMapTemplateStore organizationResourceMapTemplateStore = null!;
    private IPatientConfigurationStore patientConfigurationStore = null!;
    private IMeasureTemplateStore measureTemplateStore = null!;
    private IFacilityTemplateStore facilityTemplateStore = null!;
    private IOptions<AutomationConfig> automationConfig = null!;
    private IMongoDatabase database = null!;
    private IImportedBundleContentStore bundleContentStore = null!;
    private PatientReplacementManager patientReplacementManager = null!;
    private IMongoCollection<ImportedBundleDocument> _bundles = null!;

    public ScenariosController(
        LinkAutomationEngineStatus engine,
        IServiceProvider services,
        ILogger<ScenariosController> logger)
    {
        _engine = engine;
        _services = services;
        this.logger = logger;
    }

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var action = context.ActionDescriptor.RouteValues.TryGetValue("action", out var name) ? name : null;
        var index = string.Equals(action, nameof(Index), StringComparison.OrdinalIgnoreCase);
        if (!TryBind())
        {
            if (index)
            {
                base.OnActionExecuting(context);
                return;
            }

            context.Result = new ContentResult
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable,
                Content = _engine.Message ?? AutomationRunReader.NotConfiguredMessage,
                ContentType = "text/plain; charset=utf-8"
            };
            return;
        }

        base.OnActionExecuting(context);
    }

    private bool TryBind()
    {
        var scenarios = _services.GetService<IScenarioStore>();
        var queryPlans = _services.GetService<IQueryPlanTemplateStore>();
        var normalizations = _services.GetService<INormalizationStore>();
        var maps = _services.GetService<IOrganizationResourceMapTemplateStore>();
        var patients = _services.GetService<IPatientConfigurationStore>();
        var measures = _services.GetService<IMeasureTemplateStore>();
        var facilities = _services.GetService<IFacilityTemplateStore>();
        var config = _services.GetService<IOptions<AutomationConfig>>();
        var mongo = _services.GetService<IMongoDatabase>();
        var bundles = _services.GetService<IImportedBundleContentStore>();
        var replacement = _services.GetService<PatientReplacementManager>();
        if (!_engine.Ready || scenarios is null || queryPlans is null || normalizations is null
            || maps is null || patients is null || measures is null || facilities is null
            || config is null || mongo is null || bundles is null || replacement is null)
        {
            return false;
        }

        scenarioStore = scenarios;
        queryPlanTemplateStore = queryPlans;
        normalizationStore = normalizations;
        organizationResourceMapTemplateStore = maps;
        patientConfigurationStore = patients;
        measureTemplateStore = measures;
        facilityTemplateStore = facilities;
        automationConfig = config;
        database = mongo;
        bundleContentStore = bundles;
        patientReplacementManager = replacement;
        _bundles = database.GetCollection<ImportedBundleDocument>("automation_imported_bundles");
        return true;
    }

    private static readonly JsonSerializerOptions FhirJsonOptions = LantanaGroup.Link.Shared.Application.SerDes.LinkFhirSerializerOptions.ForFhirWithoutValidation();
    private const long LargeImportedBundleThresholdBytes = 5 * 1024 * 1024;
    internal const long MaxImportedBundleUploadBytes = 100L * 1024 * 1024;
    [HttpGet("/Automation/Scenarios")]
    [HttpGet("/Automation/Scenarios/Index")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        ViewData["Title"] = "Scenarios";
        ViewData["AutomationSection"] = "scenarios";
        if (scenarioStore is null)
        {
            ViewBag.EngineMessage = _engine.Message ?? AutomationRunReader.NotConfiguredMessage;
            return View("~/Views/Automation/Scenarios.cshtml", new List<TestScenarioDefinition>());
        }

        var scenarios = await scenarioStore.GetAllAsync(ct);
        ViewBag.QueryPlanTemplates = await queryPlanTemplateStore.GetAllAsync(ct);
        ViewBag.NormalizationSuites = await normalizationStore.GetAllSuitesAsync(ct);
        ViewBag.OrganizationResourceMaps = await organizationResourceMapTemplateStore.GetAllAsync(ct);
        ViewBag.PatientConfigurations = await patientConfigurationStore.GetAllAsync(ct);
        ViewBag.MeasureTemplates = await measureTemplateStore.GetAllAsync(ct);
        ViewBag.FacilityTemplates = await facilityTemplateStore.GetAllAsync(ct);
        return View("~/Views/Automation/Scenarios.cshtml", scenarios);
    }

    [HttpGet]
    public async Task<IActionResult> GetJson(Guid id, CancellationToken ct)
    {
        var scenario = await scenarioStore.GetByIdAsync(id, ct);
        if (scenario == null) return NotFound();
        return Json(scenario);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveInline([FromBody] TestScenarioDefinition model, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model.Name))
            return BadRequest("Scenario name is required.");

        if (model.TestRailCaseId is <= 0)
            return BadRequest("TestRail case id must be a positive integer.");

        var existing = await scenarioStore.GetByIdAsync(model.Id, ct);
        if (existing is { IsSystemScenario: true })
            return StatusCode(StatusCodes.Status403Forbidden, "Forbidden: system scenario cannot be modified.");

        model.IsSystemScenario = false;

        if (model.FacilityConfigurationMode == FacilityConfigurationMode.Facility)
        {
            if (!model.FacilityTemplateId.HasValue)
                return BadRequest("Select a facility template, or switch to A La Carte.");

            var facilityTemplate = await facilityTemplateStore.GetByIdAsync(model.FacilityTemplateId.Value, ct);
            if (facilityTemplate == null)
                return BadRequest("Facility template was not found.");

            var patientConfigError = FacilityConfigurationPolicy.ValidatePatientConfigurations(
                facilityTemplate, model.PatientCohorts);
            if (patientConfigError != null)
                return BadRequest(patientConfigError);

            model.QueryPlanTemplateId = null;
            model.NormalizationSuiteId = null;
            model.OrganizationResourceMapTemplateId = null;
            model.VendorName = null;
        }
        else if (model.FacilityConfigurationMode == FacilityConfigurationMode.AlaCarte)
        {
            model.FacilityTemplateId = null;
            model.VendorName = string.IsNullOrWhiteSpace(model.VendorName) ? null : model.VendorName.Trim();
            if (!model.QueryPlanTemplateId.HasValue)
                return BadRequest("A La Carte needs a query plan.");
        }

        foreach (var cohort in model.PatientCohorts)
        {
            if (cohort.ResourcesPerPatientMin < 1)
                cohort.ResourcesPerPatientMin = 1;
            if (cohort.ResourcesPerPatientMax < cohort.ResourcesPerPatientMin)
                cohort.ResourcesPerPatientMax = cohort.ResourcesPerPatientMin;

            cohort.ScheduledInpatientPattern ??= ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod;

            var prediction = ConfigurationQualification.Predict(
                cohort.Intent,
                cohort.ScheduledInpatientPattern);
            cohort.MeasureEligibilities = prediction.MeasureEligibilities;
            cohort.CohortQualification = prediction.CohortQualification;
        }

        // ----- Imported-patient validation (fail save on bad input) -----
        var importValidation = await ValidateImportedPatientsAsync(model, ct);
        if (importValidation != null)
            return BadRequest(importValidation);

        model.UpdatedAt = DateTimeOffset.UtcNow;
        if (model.SelectedMeasureIds.Count > 0)
        {
            var templates = await measureTemplateStore.GetByIdsAsync(model.SelectedMeasureIds, ct);
            if (templates.Count != model.SelectedMeasureIds.Distinct().Count())
                return BadRequest("One or more selected measures were not found.");
            model.SelectedMeasures = templates.Select(t => t.GenerationFamily).Distinct().ToList();
        }
        model.NormalizeMeasureSelection();

        await scenarioStore.UpsertAsync(model, ct);
        return Json(new { id = model.Id });
    }

    /// <summary>
    /// Validates the imported-patient lists on a scenario being saved. Returns a user-facing
    /// error string when validation fails, or null when the lists are acceptable.
    /// Bundle JSON must parse and contain a Patient resource whose id matches the configured
    /// PatientId; ID-based imports must have a non-empty PatientId.
    ///
    /// Note: imported patient encounter dates are NOT required to sit inside the configured
    /// Report Period. A scenario with date mismatches is a legitimate test case (proper
    /// disqualification by measure-eval). The UI surfaces the mismatch as a warning so the
    /// user can design the scenario knowingly.
    /// </summary>
    private async Task<string?> ValidateImportedPatientsAsync(TestScenarioDefinition model, CancellationToken ct)
    {
        // Validate the period itself.
        if (model.ReportPeriodStart.HasValue && model.ReportPeriodEnd.HasValue
            && model.ReportPeriodEnd.Value < model.ReportPeriodStart.Value)
            return "Report Period end must be on or after Report Period start.";

        foreach (var p in model.ImportedPatientIds ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.PatientId))
                return "Each imported patient (by ID) must have a non-empty PatientId.";
            p.Source = ImportedPatientSource.ExistingId;
            p.BundleJson = null;
        }

        foreach (var p in model.ImportedPatientBundles ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.BundleJson) && !p.UploadedBundleId.HasValue)
                return $"Imported bundle '{p.FileName ?? p.PatientId}' is missing its uploaded reference.";

            string? bundleJson = p.BundleJson;
            if (string.IsNullOrWhiteSpace(bundleJson) && p.UploadedBundleId.HasValue)
            {
                var existing = await _bundles.Find(b => b.Id == p.UploadedBundleId.Value).FirstOrDefaultAsync(ct);
                if (existing == null)
                    return $"Imported bundle '{p.FileName ?? p.PatientId}' was not found. Please re-upload the file.";
                bundleJson = await bundleContentStore.ReadAsync(existing, ct);
                if (string.IsNullOrWhiteSpace(bundleJson))
                    return $"Imported bundle '{p.FileName ?? p.PatientId}' content is missing. Please re-upload the file.";
            }

            if (string.IsNullOrWhiteSpace(bundleJson))
                return $"Imported bundle '{p.FileName ?? p.PatientId}' is missing its uploaded reference.";

            Bundle? bundle;
            try
            {
                bundle = System.Text.Json.JsonSerializer.Deserialize<Bundle>(
                    bundleJson,
                    LantanaGroup.Link.Shared.Application.SerDes.LinkFhirSerializerOptions.ForFhirWithoutValidation());
            }
            catch (Exception ex)
            {
                return $"Imported bundle '{p.FileName ?? p.PatientId}' could not be parsed as FHIR: {ex.Message}";
            }

            if (bundle?.Entry == null || bundle.Entry.Count == 0)
                return $"Imported bundle '{p.FileName ?? p.PatientId}' contains no entries.";

            var patientResource = bundle.Entry
                .Select(e => e?.Resource)
                .OfType<Patient>()
                .FirstOrDefault();

            if (patientResource == null || string.IsNullOrWhiteSpace(patientResource.Id))
                return $"Imported bundle '{p.FileName ?? "(no name)"}' must contain a Patient resource with an id.";

            if (string.IsNullOrWhiteSpace(p.PatientId))
            {
                p.PatientId = patientResource.Id;
            }
            else if (!string.Equals(p.PatientId, patientResource.Id, StringComparison.Ordinal))
            {
                return $"Imported bundle '{p.FileName ?? p.PatientId}' Patient.id '{patientResource.Id}' does not match configured PatientId '{p.PatientId}'.";
            }

            p.Source = ImportedPatientSource.Bundle;
            if (p.UploadedBundleId.HasValue)
                p.BundleJson = null;
        }

        return null;
    }

    private static DateTime? ParseFhirDateTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var dto))
            return dto.UtcDateTime;
        return null;
    }

    /// <summary>
    /// Classifies an imported patient's FHIR resources to seed per-measure Q/NQ checkboxes
    /// in the scenario editor UI. For <c>ExistingId</c> source the patient is fetched from
    /// the configured FHIR server via <c>Patient/{id}/$everything</c>; for <c>Bundle</c>
    /// source the supplied JSON is parsed directly.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxImportedBundleUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxImportedBundleUploadBytes)]
    public async Task<IActionResult> UploadImportedBundle([FromForm] UploadImportedBundleRequest request, CancellationToken ct)
    {
        if (request.File == null || request.File.Length == 0)
            return BadRequest("Bundle file is required.");
        if (request.File.Length > MaxImportedBundleUploadBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge, $"Bundle file exceeds the maximum allowed size of {MaxImportedBundleUploadBytes / (1024 * 1024)} MB.");

        var sanitizedFileName = request.File.FileName.SanitizeAndRemove().SanitizeForLog();

        logger.LogInformation("Received imported bundle upload '{FileName}' ({LengthBytes} bytes).", sanitizedFileName, request.File.Length);

        string json;
        using (var reader = new StreamReader(request.File.OpenReadStream(), Encoding.UTF8))
        {
            json = await reader.ReadToEndAsync(ct);
        }

        Bundle? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize<Bundle>(
                json,
                FhirJsonOptions);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse uploaded bundle '{FileName}' as FHIR JSON.", sanitizedFileName);
            return BadRequest($"Bundle '{sanitizedFileName}' could not be parsed as FHIR.");
        }

        if (bundle?.Entry == null || bundle.Entry.Count == 0)
            return BadRequest($"Bundle '{request.File.FileName}' contains no entries.");

        var patientResource = bundle.Entry
            .Select(e => e?.Resource)
            .OfType<Patient>()
            .FirstOrDefault();
        if (patientResource == null || string.IsNullOrWhiteSpace(patientResource.Id))
            return BadRequest($"Bundle '{request.File.FileName}' must contain a Patient resource with an id.");

        var effectiveBundle = bundle;
        var effectiveBundleJson = json;
        string? uploadWarning = null;
        var replaceAvailable = false;
        var canUseServerData = false;
        var patientExistsOnServer = false;
        var requiresReplaceForLargePatient = false;

        var existence = await TryCheckPatientExistsAsync(patientResource.Id, request.File.FileName, ct);
        patientExistsOnServer = existence.Exists == true;
        if (!string.IsNullOrWhiteSpace(existence.WarningMessage))
            uploadWarning = existence.WarningMessage;

        if (patientExistsOnServer)
        {
            replaceAvailable = true;
            requiresReplaceForLargePatient = request.File.Length >= LargeImportedBundleThresholdBytes;
            canUseServerData = !requiresReplaceForLargePatient;

            if (requiresReplaceForLargePatient)
            {
                uploadWarning =
                    $"Patient '{patientResource.Id}' already exists on the FHIR server and the uploaded bundle is large ({request.File.Length:N0} bytes). " +
                    "For large patients, use purge-and-replace to avoid partial server retrieval issues.";
            }
        }

        var organizationIds = (effectiveBundle.Entry ?? [])
            .Select(e => e?.Resource)
            .OfType<Organization>()
            .Select(o => o.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var now = DateTimeOffset.UtcNow;
        var hash = ComputeContentHash(effectiveBundleJson);

        var update = Builders<ImportedBundleDocument>.Update
            .SetOnInsert(b => b.Id, Guid.NewGuid())
            .SetOnInsert(b => b.ContentHash, hash)
            .SetOnInsert(b => b.ByteCount, 0)
            .SetOnInsert(b => b.CreatedAt, now)
            .SetOnInsert(b => b.IsLibraryEntry, false)
            .Set(b => b.PatientId, patientResource.Id)
            .Set(b => b.FileName, request.File.FileName)
            .Set(b => b.UpdatedAt, now);

        var doc = await _bundles.FindOneAndUpdateAsync(
            b => b.ContentHash == hash,
            update,
            new FindOneAndUpdateOptions<ImportedBundleDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After },
            ct);

        var stored = await bundleContentStore.StoreAsync(doc.Id, doc.ContentHash, effectiveBundleJson, ct);
        await _bundles.UpdateOneAsync(
            b => b.Id == doc.Id,
            Builders<ImportedBundleDocument>.Update
                .Set(b => b.BundleBlobName, stored.BlobName)
                .Set(b => b.ByteCount, stored.ByteCount)
                .Set(b => b.BundleJson, null)
                .Set(b => b.UpdatedAt, now),
            cancellationToken: ct);

        logger.LogInformation(
            "Stored imported bundle '{FileName}' for patient '{PatientId}' in ABS blob '{BlobName}' ({ByteCount} bytes).",
            sanitizedFileName,
            patientResource.Id.SanitizeForLog(),
            stored.BlobName.SanitizeForLog(),
            stored.ByteCount);

        return Json(new
        {
            bundleId = doc.Id,
            patientId = patientResource.Id,
            fileName = request.File.FileName,
            byteCount = stored.ByteCount,
            warningMessage = uploadWarning,
            replaceAvailable,
            patientExistsOnServer,
            canUseServerData,
            requiresReplaceForLargePatient,
            organizationId = organizationIds.Count == 1 ? organizationIds[0] : null,
            organizationIds
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplacePatientOnFhirServer([FromBody] ReplacePatientOnFhirServerRequest request, CancellationToken ct)
    {
        if (request.UploadedBundleId == Guid.Empty)
            return BadRequest("UploadedBundleId is required.");
        if (string.IsNullOrWhiteSpace(request.PatientId))
            return BadRequest("PatientId is required.");

        var doc = await _bundles.Find(b => b.Id == request.UploadedBundleId).FirstOrDefaultAsync(ct);
        if (doc == null)
            return NotFound("Uploaded bundle not found.");

        var bundleJson = await bundleContentStore.ReadAsync(doc, ct);
        if (string.IsNullOrWhiteSpace(bundleJson))
            return BadRequest("Uploaded bundle content is missing.");

        var patientId = request.PatientId.Trim();
        List<Bundle.EntryComponent> entries;
        try
        {
            entries = ImportedPatientLoader.ParseBundleEntries(bundleJson, patientId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse uploaded bundle {BundleId} for replay.", request.UploadedBundleId);
            return BadRequest("Failed to parse uploaded bundle for replay.");
        }

        var resourcesToDelete = entries
            .Select(e => e.Request?.Url)
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(url => url!.StartsWith("Patient/", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .Cast<string>()
            .ToList();

        var patientIdForLog = request.PatientId.SanitizeForLog();
        var replayBundles = BuildReplayBundles(entries, patientId);
        var operationId = patientReplacementManager.Start(patientId, resourcesToDelete, replayBundles, ct);

        logger.LogInformation(
            "Queued FHIR-server replacement {OperationId} for patient '{PatientId}' using uploaded bundle '{BundleId}'. Deleting {DeleteCount} resource path(s) first.",
            operationId,
            patientIdForLog,
            request.UploadedBundleId,
            resourcesToDelete.Count);

        return Json(new
        {
            operationId,
            statusUrl = Url.Action(nameof(GetPatientReplacementStatus), new { operationId })
        });
    }

    [HttpGet]
    public IActionResult GetPatientReplacementStatus(Guid operationId)
    {
        var status = patientReplacementManager.GetStatus(operationId);
        return status == null ? NotFound("Patient replacement operation not found.") : Json(status);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DiscardUploadedBundle([FromBody] DiscardUploadedBundleRequest request, CancellationToken ct)
    {
        if (request.UploadedBundleId == Guid.Empty)
            return BadRequest("UploadedBundleId is required.");

        var doc = await _bundles.Find(b => b.Id == request.UploadedBundleId).FirstOrDefaultAsync(ct);
        if (doc == null)
            return Json(new { success = true, deleted = false, message = "Bundle not found; nothing to discard." });

        if (doc.IsLibraryEntry || (doc.ScenarioIds?.Count ?? 0) > 0)
        {
            return Json(new
            {
                success = true,
                deleted = false,
                message = "Bundle was retained because it is already referenced."
            });
        }

        await bundleContentStore.DeleteAsync(doc, ct);
        await _bundles.DeleteOneAsync(b => b.Id == doc.Id, ct);

        logger.LogInformation("Discarded uploaded bundle '{BundleId}' (unreferenced).", doc.Id);
        return Json(new { success = true, deleted = true });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClassifyImported([FromBody] ClassifyImportedRequest request, CancellationToken ct)
    {
        if (request == null)
            return BadRequest("Request body is required.");
        if (request.Measures == null || request.Measures.Count == 0)
            return BadRequest("At least one measure is required for classification.");

        string bundleJson;
        try
        {
            if (request.Source == ImportedPatientSource.ExistingId)
            {
                if (string.IsNullOrWhiteSpace(request.PatientId))
                    return BadRequest("PatientId is required for ExistingId source.");

                var cfg = automationConfig.Value;
                var loader = new FhirDataLoader(cfg.FhirServerBase, cfg.FhirServerOAuth, cfg.FhirServerBasicAuth);
                bundleJson = await loader.FetchPatientEverythingAsync(request.PatientId.Trim(), ct);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(request.BundleJson))
                {
                    bundleJson = request.BundleJson;
                }
                else if (request.UploadedBundleId.HasValue)
                {
                    var existing = await _bundles.Find(b => b.Id == request.UploadedBundleId.Value).FirstOrDefaultAsync(ct);
                    if (existing == null)
                        return BadRequest("Uploaded bundle was not found. Please re-upload.");
                    bundleJson = await bundleContentStore.ReadAsync(existing, ct) ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(bundleJson))
                        return BadRequest("Uploaded bundle content is missing. Please re-upload.");
                }
                else
                {
                    return BadRequest("BundleJson or UploadedBundleId is required for Bundle source.");
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load patient data for classification.");
            return BadRequest("Failed to load patient data.");
        }

        Bundle? bundle;
        try
        {
            bundle = System.Text.Json.JsonSerializer.Deserialize<Bundle>(
                bundleJson,
                LantanaGroup.Link.Shared.Application.SerDes.LinkFhirSerializerOptions.ForFhirWithoutValidation());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse FHIR bundle for classification.");
            return BadRequest("Failed to parse FHIR bundle.");
        }

        if (bundle?.Entry == null || bundle.Entry.Count == 0)
            return BadRequest("FHIR bundle contains no entries.");

        var entries = bundle.Entry.Where(e => e?.Resource != null).ToList();

        var patientResource = entries
            .Select(e => e.Resource)
            .OfType<Patient>()
            .FirstOrDefault();

        var resolvedPatientId = patientResource?.Id ?? request.PatientId;

        var classification = ImportedPatientClassifier.Classify(entries, request.Measures);

        // Compute encounter date range so the UI can auto-suggest a Report Period.
        DateTime? encStart = null, encEnd = null;
        foreach (var enc in entries.Select(e => e.Resource).OfType<Encounter>())
        {
            if (enc.Period == null) continue;
            var s = ParseFhirDateTime(enc.Period.Start);
            var e = ParseFhirDateTime(enc.Period.End) ?? s;
            if (s.HasValue && (encStart == null || s.Value < encStart.Value)) encStart = s;
            if (e.HasValue && (encEnd == null || e.Value > encEnd.Value)) encEnd = e;
        }

        var organizationIds = entries
            .Select(e => e.Resource)
            .OfType<Organization>()
            .Select(o => o.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return Json(new
        {
            patientId = resolvedPatientId,
            measureEligibilities = classification.MeasureEligibilities
                .ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.ToString()),
            detectedClinicalScenarioId = classification.DetectedClinicalScenarioId,
            encounterStart = encStart?.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            encounterEnd = encEnd?.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            organizationId = organizationIds.Count == 1 ? organizationIds[0] : null,
            organizationIds
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetQuickLaunchMetadata(
    Guid id,
    CancellationToken ct)
    {
        var scenario = await scenarioStore.GetByIdAsync(id, ct);

        if (scenario == null)
            return NotFound();

        return Json(new
        {
            id = scenario.Id,
            name = scenario.Name,
            description = scenario.Description ?? string.Empty,
            method = scenario.ReportMethod.ToString(),
            type = scenario.IsSystemScenario ? "System" : "Custom",
            measures = scenario.SelectedMeasures
                .Select(ProfiledMeasureCatalog.GetDisplayName)
                .ToList(),
            updatedAt = scenario.UpdatedAt.ToUnixTimeMilliseconds()
        });
    }

    [DataContract]
    public sealed class ClassifyImportedRequest
    {
        [DataMember]
        public ImportedPatientSource Source { get; set; } = ImportedPatientSource.ExistingId;
        [DataMember]
        public string? PatientId { get; set; }
        [DataMember]
        public string? BundleJson { get; set; }
        [DataMember]
        public Guid? UploadedBundleId { get; set; }
        [DataMember]
        public List<ProfiledMeasureType> Measures { get; set; } = [];
    }

    [DataContract]
    public sealed class UploadImportedBundleRequest
    {
        [DataMember]
        public IFormFile? File { get; set; }
    }

    [DataContract]
    public sealed class ReplacePatientOnFhirServerRequest
    {
        [DataMember]
        public Guid UploadedBundleId { get; set; }
        [DataMember]
        public string PatientId { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class DiscardUploadedBundleRequest
    {
        [DataMember]
        public Guid UploadedBundleId { get; set; }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteInline([FromBody] IdRequest request, CancellationToken ct)
    {
        if (!this.TryValidateIdRequest(request, out var badRequest))
            return badRequest;

        var scenario = await scenarioStore.GetByIdAsync(request.Id, ct);
        if (scenario == null) return NotFound();
        if (scenario.IsSystemScenario) return StatusCode(StatusCodes.Status403Forbidden, "Forbidden: system scenario cannot be deleted.");

        await scenarioStore.DeleteAsync(request.Id, ct);
        return Ok();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CloneInline([FromBody] IdRequest request, CancellationToken ct)
    {
        if (!this.TryValidateIdRequest(request, out var badRequest))
            return badRequest;

        var source = await scenarioStore.GetByIdAsync(request.Id, ct);
        if (source == null) return NotFound();

        var scenarios = await scenarioStore.GetAllAsync(ct);
        var cloneName = CloneNameRules.NextCloneName(source.Name, scenarios.Select(s => s.Name));

        var clone = new TestScenarioDefinition
        {
            Id = Guid.NewGuid(),
            Name = cloneName,
            Description = source.Description,
            TestRailCaseId = source.TestRailCaseId,
            IsSystemScenario = false,
            ReportMethod = source.ReportMethod,
            SelectedMeasures = [.. source.SelectedMeasures],
            SelectedMeasureIds = [.. source.SelectedMeasureIds],
            Seed = source.Seed,
            PatientCount = source.PatientCount,
            EnableDmrp = source.EnableDmrp,
            EnableVaas = source.EnableVaas,
            PatientCohorts = source.PatientCohorts
                .Select(c => new PatientCohortDefinition
                {
                    PatientCount = c.PatientCount,
                    CohortQualification = c.CohortQualification,
                    MeasureEligibilities = new(c.MeasureEligibilities),
                    EligibleClinicalScenarioIds = [.. c.EligibleClinicalScenarioIds],
                    ResourcesPerPatientMin = c.ResourcesPerPatientMin,
                    ResourcesPerPatientMax = c.ResourcesPerPatientMax,
                    ScheduledInpatientPattern = c.ScheduledInpatientPattern,
                    PatientConfigurationId = c.PatientConfigurationId,
                    Intent = PatientGenerationIntent.Clone(c.Intent)
                })
                .ToList(),
            FacilityConfigurationMode = source.FacilityConfigurationMode,
            FacilityTemplateId = source.FacilityTemplateId,
            VendorName = source.VendorName,
            QueryPlanTemplateId = source.QueryPlanTemplateId,
            NormalizationSuiteId = source.NormalizationSuiteId,
            OrganizationResourceMapTemplateId = source.OrganizationResourceMapTemplateId,
            CleanupServiceData = source.CleanupServiceData,
            CleanupFhirData = source.CleanupFhirData,
            IsMetricsRun = source.IsMetricsRun,
            BenchmarkKey = source.BenchmarkKey,
            TargetDurationSeconds = source.TargetDurationSeconds,
            Concurrency = source.Concurrency,
            FailRunOnBenchmark = source.FailRunOnBenchmark,
            IsLiveSimulation = source.IsLiveSimulation,
            ReportingWindowMinutes = source.ReportingWindowMinutes,
            ReportPeriodStart = source.ReportPeriodStart,
            ReportPeriodEnd = source.ReportPeriodEnd,
            ImportedPatientIds = source.ImportedPatientIds
                .Select(p => new ImportedPatientInput
                {
                    Source = p.Source,
                    PatientId = p.PatientId,
                    FileName = p.FileName,
                    UploadedBundleId = p.UploadedBundleId,
                    BundleJson = p.BundleJson,
                    AutoDetect = p.AutoDetect,
                    MeasureEligibilities = new(p.MeasureEligibilities),
                    DetectedClinicalScenarioId = p.DetectedClinicalScenarioId
                })
                .ToList(),
            ImportedPatientBundles = source.ImportedPatientBundles
                .Select(p => new ImportedPatientInput
                {
                    Source = p.Source,
                    PatientId = p.PatientId,
                    FileName = p.FileName,
                    UploadedBundleId = p.UploadedBundleId,
                    BundleJson = p.BundleJson,
                    AutoDetect = p.AutoDetect,
                    MeasureEligibilities = new(p.MeasureEligibilities),
                    DetectedClinicalScenarioId = p.DetectedClinicalScenarioId
                })
                .ToList(),
            UpdatedAt = DateTimeOffset.UtcNow
        };

        await scenarioStore.UpsertAsync(clone, ct);
        return Json(new { id = clone.Id });
    }

    private static string ComputeContentHash(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    private async Task<(bool? Exists, string? WarningMessage)> TryCheckPatientExistsAsync(
        string patientId,
        string fileName,
        CancellationToken ct)
    {
        var cfg = automationConfig.Value;
        var loader = new FhirDataLoader(cfg.FhirServerBase, cfg.FhirServerOAuth, cfg.FhirServerBasicAuth);

        try
        {
            var exists = await loader.PatientExistsAsync(patientId, ct);
            return (exists, null);
        }
        catch (Exception ex)
        {
            var sanitizedFileName = fileName.SanitizeAndRemove().SanitizeForLog();
            logger.LogWarning(
                ex,
                "Failed checking if uploaded patient '{PatientId}' from file '{FileName}' exists on FHIR server.",
                patientId.SanitizeForLog(),
                sanitizedFileName);

            var warning =
                $"Automation UI could not check whether patient '{patientId}' exists on the FHIR server. " +
                "The uploaded bundle will be used as provided.";

            return (null, warning);
        }
    }

    private static IReadOnlyList<(string Name, string Json)> BuildReplayBundles(
        IReadOnlyList<Bundle.EntryComponent> entries,
        string patientId)
    {
        const int maxEntriesPerBundle = 500;
        var bundles = new List<(string Name, string Json)>();
        var chunkIndex = 0;

        for (var offset = 0; offset < entries.Count; offset += maxEntriesPerBundle)
        {
            var chunk = entries.Skip(offset).Take(maxEntriesPerBundle).ToList();
            var replay = new Bundle
            {
                Type = Bundle.BundleType.Batch,
                Entry = chunk
            };

            var json = JsonSerializer.Serialize(replay, FhirJsonOptions);
            bundles.Add(($"{patientId}_replace_chunk{++chunkIndex:00}", json));
        }

        return bundles;
    }

}
