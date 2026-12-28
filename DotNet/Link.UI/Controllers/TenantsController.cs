using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.UI.Models;
using Link.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Link.UI.Controllers;

/// <summary>
/// Tenant list and the facility hub (identity, census, query dispatch, data acquisition, normalization) via LinkSDK.
/// </summary>
public sealed class TenantsController : Controller
{
    private readonly IFacilityServiceClient _facilityServiceClient;
    private readonly FacilityHubService _hub;
    private readonly FacilityViewService _view;
    private readonly ConfigurationService _configuration;
    private readonly IOptions<LinkUiFeatureOptions> _features;
    private readonly ILogger<TenantsController> _logger;

    public TenantsController(
        IFacilityServiceClient facilityServiceClient,
        FacilityHubService hub,
        FacilityViewService view,
        ConfigurationService configuration,
        IOptions<LinkUiFeatureOptions> features,
        ILogger<TenantsController> logger)
    {
        _facilityServiceClient = facilityServiceClient;
        _hub = hub;
        _view = view;
        _configuration = configuration;
        _features = features;
        _logger = logger;
    }

    public async Task<IActionResult> Index(
        [FromQuery] TenantListQueryParameters? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var p = parameters ?? new TenantListQueryParameters();
        var search = p.Search;
        var includeDeleted = p.IncludeDeleted;
        var scope = p.Scope;
        var sortBy = p.SortBy;
        var sortOrder = p.SortOrder;
        var page = p.Page;
        var pageSize = p.PageSize;
        ViewData["Title"] = "Tenants";
        var automationOn = _features.Value.AutomationEnabled;
        var normalized = automationOn ? AutomationMarkRules.NormalizeScope(scope) : AutomationMarkRules.Real;
        var sort = TenantListRules.NormalizeSort(sortBy);
        var order = TenantListRules.NormalizeOrder(sortOrder);
        var size = TenantListRules.ClampPageSize(pageSize);
        var number = TenantListRules.ClampPage(page);

        try
        {
            var response = await _facilityServiceClient.SearchFacilitiesPageAsync(
                isTest: TenantListRules.IsTestFilter(automationOn, scope),
                sortBy: sort,
                sortOrder: order,
                pageSize: size,
                pageNumber: number,
                search: search,
                includeDeleted: includeDeleted,
                cancellationToken: cancellationToken);
            // Tenant answers an empty search with 200 and no records; before LEGLINK-1713 it was a
            // 204 with no body. Both are the same empty list here, so the two builds can be mixed.
            if (response.StatusCode == StatusCodes.Status204NoContent
                || (response.IsSuccessStatusCode && response.Body is { Records.Count: 0 }))
            {
                return View(new TenantListViewModel
                {
                    Search = search,
                    Scope = normalized,
                    IncludeDeleted = includeDeleted,
                    Tenants = [],
                    LoadedSuccessfully = true,
                    Page = 1,
                    PageSize = size,
                    TotalCount = 0,
                    TotalPages = 0,
                    SortBy = sort,
                    SortOrder = order
                });
            }

            if (!response.IsSuccessStatusCode || response.Body is null)
            {
                _logger.LogWarning(
                    "Facility list failed with status {StatusCode}. RequestUrl={RequestUrl} TraceId={TraceId}",
                    response.StatusCode,
                    response.RequestUrl.SanitizeForLog(),
                    response.TraceId.SanitizeForLog());
                return View(FacilityListError(search, includeDeleted, normalized, response.StatusCode, sort, order, size));
            }

            var metadata = response.Body.Metadata;
            var total = metadata is null || metadata.TotalCount < 0
                ? response.Body.Records.Count
                : metadata.TotalCount > int.MaxValue ? int.MaxValue : (int)metadata.TotalCount;
            var pages = metadata is null || metadata.TotalPages < 0
                ? 0
                : metadata.TotalPages > int.MaxValue ? int.MaxValue : (int)metadata.TotalPages;

            return View(new TenantListViewModel
            {
                Search = search,
                Scope = normalized,
                IncludeDeleted = includeDeleted,
                Tenants = response.Body.Records.Select(ToListItem).ToList(),
                LoadedSuccessfully = true,
                Page = metadata is null || metadata.PageNumber < 1 ? number : metadata.PageNumber,
                PageSize = metadata is null || metadata.PageSize < 1 ? size : metadata.PageSize,
                TotalCount = total,
                TotalPages = pages,
                SortBy = sort,
                SortOrder = order
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Facility list call threw");
            return View(new TenantListViewModel
            {
                Search = search,
                Scope = normalized,
                IncludeDeleted = includeDeleted,
                LoadedSuccessfully = false,
                ErrorMessage = "Tenant service call failed.",
                PageSize = size,
                SortBy = sort,
                SortOrder = order
            });
        }
    }

    private static TenantListItem ToListItem(FacilityModel item)
    {
        var id = item.FacilityId ?? string.Empty;
        return new TenantListItem
        {
            FacilityId = id,
            DisplayName = string.IsNullOrWhiteSpace(item.FacilityName) ? id : item.FacilityName,
            NhsnOrgId = string.IsNullOrWhiteSpace(item.NhsnOrgId) ? null : item.NhsnOrgId.Trim(),
            IsDeleted = item.IsDeleted == true,
            IsTest = item.IsTest == true
        };
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(
        string? id,
        TenantListQueryParameters? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var p = parameters ?? new TenantListQueryParameters();
        var search = p.Search;
        var includeDeleted = p.IncludeDeleted;
        var scope = p.Scope;
        var sortBy = p.SortBy;
        var sortOrder = p.SortOrder;
        var page = p.Page;
        var pageSize = p.PageSize;
        var result = await _view.RestoreFacilityAsync(id, cancellationToken);
        if (result.Succeeded)
            TempData["Message"] = result.Message;
        else
            TempData["Error"] = result.Message;

        return RedirectToAction(nameof(Index), new
        {
            search,
            includeDeleted,
            page,
            pageSize,
            sortBy,
            sortOrder,
            scope = _features.Value.AutomationEnabled ? AutomationMarkRules.ScopeForQuery(scope) : null
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        ViewData["Title"] = "New facility";
        return View("Facility", await _hub.LoadCreateAsync(cancellationToken));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FacilityEditInput input, CancellationToken cancellationToken)
    {
        var result = await _hub.CreateAsync(input, cancellationToken);
        return await FromResult(result, "New facility");
    }

    [HttpGet]
    public async Task<IActionResult> Facility(
        [FromRoute] string? id,
        [FromQuery] FacilityDetailQueryParameters? parameters,
        CancellationToken cancellationToken)
    {
        var p = parameters ?? new FacilityDetailQueryParameters();
        var planType = p.PlanType;
        var planEdit = p.PlanEdit;
        var orgConfig = p.OrgConfig;
        var operationId = p.OperationId;
        var operationType = p.OperationType;
        var sequenceType = p.SequenceType;
        var operationPage = p.OperationPage;
        var page = await _hub.LoadEditAsync(
            id,
            planType.Sanitize(),
            orgConfig,
            cancellationToken,
            operationId.Sanitize(),
            operationType.Sanitize(),
            sequenceType.Sanitize(),
            operationPage ?? 1);
        if (!page.IsCreate && !page.NotFound && string.IsNullOrWhiteSpace(page.LoadError) && !string.IsNullOrWhiteSpace(page.FacilityId))
            page.Notification = await _configuration.LoadFacilityNotificationAsync(page.FacilityId, cancellationToken);
        RestoreNormalizationTempData(page);
        var editor = planEdit.Sanitize();
        if (string.Equals(editor, "add", StringComparison.OrdinalIgnoreCase)
            || string.Equals(editor, "edit", StringComparison.OrdinalIgnoreCase))
            page.QueryPlanEditor = editor.ToLowerInvariant();
        ViewData["Title"] = page.FacilityName ?? page.FacilityId ?? "Facility";
        return View(page);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveFacility([FromRoute] string? id, FacilityEditInput input, CancellationToken cancellationToken)
    {
        var result = await _hub.UpdateAsync(id, input, cancellationToken);
        return await FromResult(result, input.FacilityName ?? id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveCensus(
        [FromRoute] string? id,
        bool enabled,
        string? scheduledTrigger,
        bool censusExists,
        CancellationToken cancellationToken)
    {
        var result = await _hub.SaveCensusAsync(id, enabled, scheduledTrigger, censusExists, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCensus([FromRoute] string? id, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteCensusAsync(id, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveQueryDispatch(
        [FromRoute] string? id,
        List<DispatchScheduleInput>? schedules,
        bool queryDispatchExists,
        CancellationToken cancellationToken)
    {
        var result = await _hub.SaveQueryDispatchAsync(id, schedules, queryDispatchExists, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQueryDispatch([FromRoute] string? id, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteQueryDispatchAsync(id, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveFhirQuery([FromRoute] string? id, FhirQueryPanel input, CancellationToken cancellationToken)
    {
        var result = await _hub.SaveFhirQueryAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteFhirQuery([FromRoute] string? id, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteFhirQueryAsync(id, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveFhirList([FromRoute] string? id, FhirListPanel input, CancellationToken cancellationToken)
    {
        var result = await _hub.SaveFhirListAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteFhirList([FromRoute] string? id, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteFhirListAsync(id, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveQueryPlan([FromRoute] string? id, QueryPlanPanel input, CancellationToken cancellationToken)
    {
        var result = await _hub.SaveQueryPlanAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQueryPlan([FromRoute] string? id, string? type, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteQueryPlanAsync(id, type, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveReportingOrg([FromRoute] string? id, ReportingOrgPanel input, CancellationToken cancellationToken)
    {
        var result = await _hub.SaveReportingOrgAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteReportingOrg([FromRoute] string? id, int? configId, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteReportingOrgAsync(id, configId, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSftp([FromRoute] string? id, SftpPanel input, CancellationToken cancellationToken)
    {
        var result = await _hub.SaveSftpAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSftp([FromRoute] string? id, string? configurationId, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteSftpAsync(id, configurationId, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSftpCredentials([FromRoute] string? id, CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteSftpCredentialsAsync(id, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TestSavedSftp([FromRoute] string? id, CancellationToken cancellationToken)
    {
        var result = await _hub.TestSavedSftpAsync(id, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TestSftp([FromRoute] string? id, SftpPanel input, CancellationToken cancellationToken)
    {
        var result = await _hub.TestSftpAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveOperation(
        [FromRoute] string? id,
        NormalizationOperationInput input,
        CancellationToken cancellationToken)
    {
        var result = await _hub.SaveOperationAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(256 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 256 * 1024)]
    public async Task<IActionResult> ImportExtensionUrls(
        [FromRoute] string? id,
        IFormFile? csv,
        CancellationToken cancellationToken)
    {
        string? text = null;
        var tooLarge = csv is { Length: > FacilityNormalizationRules.MaxImportCharacters };
        if (csv is { Length: > 0 } && !tooLarge)
        {
            using var reader = new StreamReader(csv.OpenReadStream());
            text = await reader.ReadToEndAsync(cancellationToken);
        }

        var result = await _hub.ImportExtensionUrlsAsync(id, text, tooLarge, cancellationToken);
        return RedirectNormalizationStay(result, operationId: null)
            ?? await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteOperation(
        [FromRoute] string? id,
        string? operationId,
        CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteOperationAsync(id, operationId.Sanitize(), cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveOperationSequence(
        [FromRoute] string? id,
        NormalizationSequenceInput input,
        CancellationToken cancellationToken)
    {
        input.ResourceType = input.ResourceType.Sanitize();
        var result = await _hub.SaveOperationSequenceAsync(id, input, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteOperationSequence(
        [FromRoute] string? id,
        string? resourceType,
        CancellationToken cancellationToken)
    {
        var result = await _hub.DeleteOperationSequenceAsync(id, resourceType.Sanitize(), cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TestOperation(
        [FromRoute] string? id,
        string? operationId,
        string? testResource,
        CancellationToken cancellationToken)
    {
        var operation = operationId.Sanitize();
        var result = await _hub.TestOperationAsync(id, operation, testResource, cancellationToken);
        return RedirectNormalizationStay(result, operation)
            ?? await FromResult(result, id ?? "Facility");
    }

    [HttpGet]
    public async Task<IActionResult> View([FromRoute] string? id, FacilityViewQuery query, CancellationToken cancellationToken)
    {
        var page = await _view.LoadAsync(id, query, cancellationToken);
        ViewData["Title"] = page.FacilityName ?? page.FacilityId ?? "Facility";
        return View(page);
    }

    [HttpGet]
    public async Task<IActionResult> Report(
        [FromRoute] string? id,
        string? reportId,
        ReportPageQuery query,
        [FromServices] ReportProgressService progress,
        CancellationToken cancellationToken)
    {
        // Old patient deep links on this screen now open the manifest Patients tab on that patient.
        var deepLink = FacilityViewRules.Clean(query.Patient) ?? FacilityViewRules.Clean(query.PatientId);
        if (deepLink is not null && !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(reportId))
            return Redirect(Url.Action("Manifest", "Reports", new { facilityId = id.Trim(), reportId = reportId.Trim(), tab = "patients", q = deepLink })!);

        var page = await _view.LoadReportAsync(id, reportId, query, cancellationToken);
        await AttachProgressAsync(page, progress, cancellationToken);
        await AttachAutomationRunAsync(page, cancellationToken);
        ViewData["Title"] = page.ReportId.Length == 0 ? "Report" : page.ReportId;
        return View(page);
    }

    /// <summary>
    /// The report page's live region. A confirmed missing report renders its empty state and stops polling.
    /// A failed read is tried once more. If it is still failing, 503 leaves the page in place and the timer running.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> ReportLive(
        [FromRoute] string? id,
        string? reportId,
        [FromServices] ReportProgressService progress,
        CancellationToken cancellationToken)
    {
        try
        {
            var page = await ReportLiveRules.LoadWithRetryAsync(
                ct => _view.LoadReportAsync(id, reportId, new ReportPageQuery(), ct),
                (model, ct) => AttachProgressAsync(model, progress, ct),
                ReportLiveRules.RetryBackoff,
                cancellationToken);

            if (page.Report is null && string.IsNullOrWhiteSpace(page.LoadError))
            {
                page.NotFound = true;
                page.LoadError = "That report was not found.";
            }

            Response.Headers.CacheControl = "no-store";
            // live-region.js keeps the timer on any non-OK response and only stops on data-au-final.
            if (ReportLiveRules.ShouldRetry(page))
                return StatusCode(StatusCodes.Status503ServiceUnavailable);

            return PartialView("_ReportLive", page);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            Response.Headers.CacheControl = "no-store";
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    /// <summary>Automation reports (test facility, Automation on) also show their run on this page.</summary>
    private async Task AttachAutomationRunAsync(ReportDetailModel page, CancellationToken cancellationToken)
    {
        // Real reports never carry a run. A report that is gone may be one an Automation run removed with its test facility.
        var reportGone = page.Report is null && !string.IsNullOrWhiteSpace(page.ReportId);
        if (!page.IsTest && !reportGone)
            return;
        var services = HttpContext.RequestServices;
        var features = services.GetService<Microsoft.Extensions.Options.IOptions<LinkUiFeatureOptions>>()?.Value;
        if (features?.AutomationEnabled != true)
            return;
        var reader = services.GetService<AutomationRunReader>();
        if (reader is null)
            return;
        var runId = await reader.FindRunIdByReportAsync(page.ReportId, cancellationToken);
        if (runId is not Guid id)
            return;
        var logger = services.GetRequiredService<ILogger<TenantsController>>();
        page.AutomationRun = await AutomationRunDetailFiller.LoadAsync(this, services, logger, id, cancellationToken);
    }

    private static async Task AttachProgressAsync(ReportDetailModel page, ReportProgressService progress, CancellationToken cancellationToken)
    {
        if (page.Schedule is null || page.Report is null)
            return;
        try
        {
            page.Progress = await progress.LoadAsync(page.Schedule, DateTime.UtcNow, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Progress is extra; the report card still renders and the pipeline card shows its empty state.
            page.Progress = null;
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> ResubmitReport(
        [FromRoute] string? id,
        string? targetId,
        bool bypassSubmission,
        FacilityViewQuery query,
        CancellationToken cancellationToken) =>
        ReportAction(id, query, cancellationToken, () => _view.ResubmitAsync(id, targetId, bypassSubmission, cancellationToken));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> AbortReport(
        [FromRoute] string? id,
        string? targetId,
        FacilityViewQuery query,
        CancellationToken cancellationToken) =>
        ReportAction(id, query, cancellationToken, () => _view.AbortAsync(id, targetId, cancellationToken));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> CleanUpReport(
        [FromRoute] string? id,
        string? targetId,
        FacilityViewQuery query,
        CancellationToken cancellationToken) =>
        ReportAction(id, query, cancellationToken, () => _view.CleanUpAsync(id, targetId, cancellationToken));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> RestoreReport(
        [FromRoute] string? id,
        string? targetId,
        FacilityViewQuery query,
        CancellationToken cancellationToken) =>
        ReportAction(id, query, cancellationToken, () => _view.RestoreReportAsync(id, targetId, cancellationToken));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove([FromRoute] string? id, CancellationToken cancellationToken)
    {
        var result = await _hub.SoftDeleteAsync(id, cancellationToken);
        return await FromResult(result, id ?? "Facility");
    }

    private TenantListViewModel FacilityListError(
        string? search,
        bool includeDeleted,
        string scope,
        int statusCode,
        string sortBy,
        string sortOrder,
        int pageSize)
    {
        var detail = statusCode == 0
            ? "Tenant service could not be reached."
            : $"Tenant service returned HTTP {statusCode}.";
        return new TenantListViewModel
        {
            Search = search,
            Scope = scope,
            IncludeDeleted = includeDeleted,
            LoadedSuccessfully = false,
            ErrorMessage = "Unable to load tenants. " + detail +
                           " Confirm ServiceRegistry:TenantService:TenantServiceUrl and Link token settings.",
            PageSize = pageSize,
            SortBy = sortBy,
            SortOrder = sortOrder
        };
    }

    private IActionResult? RedirectNormalizationStay(FacilityWriteResult result, string? operationId)
    {
        if (result.RedirectToList || result.RedirectFacilityId is not null || result.Page is null)
            return null;

        var page = result.Page;
        if (page.NotFound || string.IsNullOrWhiteSpace(page.FacilityId))
            return null;

        var panel = page.Normalization;
        var hasResult = !string.IsNullOrWhiteSpace(panel.TestResult);
        var hasError = !string.IsNullOrWhiteSpace(page.NormalizationError);
        if (!hasResult && !hasError)
            return null;

        if (hasResult)
        {
            TempData["NormalizationTestResult"] = panel.TestResult;
            TempData["NormalizationTestFailed"] = panel.TestFailed ? "1" : "0";
        }

        var posted = panel.Editor.TestResource;
        if (!string.IsNullOrEmpty(posted) && posted.Length <= 4000)
            TempData["NormalizationTestResource"] = posted;

        if (hasError)
            TempData["NormalizationError"] = page.NormalizationError;

        var openId = panel.EditorOpen
            ? (string.IsNullOrWhiteSpace(operationId) ? panel.Editor.OperationId : operationId)
            : null;
        return RedirectToAction(nameof(Facility), new { id = page.FacilityId, operationId = openId });
    }

    private void RestoreNormalizationTempData(FacilityHubViewModel page)
    {
        if (TempData["NormalizationError"] is string error && string.IsNullOrWhiteSpace(page.NormalizationError))
            page.NormalizationError = error;

        if (TempData["NormalizationTestResult"] is string testResult)
        {
            page.Normalization.TestResult = testResult;
            page.Normalization.TestFailed = string.Equals(
                TempData["NormalizationTestFailed"] as string,
                "1",
                StringComparison.Ordinal);
        }

        if (TempData["NormalizationTestResource"] is string resource
            && page.Normalization.EditorOpen
            && string.IsNullOrEmpty(page.Normalization.Editor.TestResource))
            page.Normalization.Editor.TestResource = resource;
    }

    private Task<IActionResult> FromResult(FacilityWriteResult result, string title)
    {
        if (result.RedirectToList)
        {
            TempData["Message"] = result.RedirectMessage;
            return Task.FromResult<IActionResult>(RedirectToAction(nameof(Index)));
        }

        if (result.RedirectFacilityId is not null)
        {
            TempData["Message"] = result.RedirectMessage;
            return Task.FromResult<IActionResult>(RedirectToAction(nameof(Facility), new
            {
                id = result.RedirectFacilityId,
                planType = result.RedirectPlanType,
                orgConfig = result.RedirectReportingOrgId,
                sequenceType = result.RedirectSequenceType,
                operationPage = result.RedirectOperationPage
            }));
        }

        ViewData["Title"] = title;
        return Task.FromResult<IActionResult>(View("Facility", result.Page));
    }

    private async Task<IActionResult> ReportAction(
        string? id,
        FacilityViewQuery query,
        CancellationToken cancellationToken,
        Func<Task<FacilityViewAction>> action)
    {
        var result = await action();
        if (result.Succeeded)
            TempData["Message"] = result.Message;
        else
            TempData["Error"] = result.Message;

        var route = new RouteValueDictionary { ["id"] = id };
        foreach (var (key, value) in query.ToRoute())
            route[key] = value;
        return RedirectToAction(nameof(View), route);
    }
}
