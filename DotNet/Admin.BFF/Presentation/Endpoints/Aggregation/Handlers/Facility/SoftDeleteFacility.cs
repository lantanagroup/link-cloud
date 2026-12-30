using LantanaGroup.Link.LinkAdmin.BFF.Application.Clients;
using LantanaGroup.Link.LinkAdmin.BFF.Application.Models.Facility;
using LantanaGroup.Link.LinkAdmin.BFF.Infrastructure.Extensions;
using LantanaGroup.Link.Shared.Application.Services.Security;
using System.Text.Json;

namespace LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Facility;

public static class SoftDeleteFacility
{
    public static async Task<IResult> Handle(
        ILoggerFactory loggerFactory,
        HttpContext context,
        TenantService tenantService,
        ReportService reportService,
        DataAcquisitionService dataAcquisitionService,
        CensusService censusService,
        string facilityId)
    {
        var logger = loggerFactory.CreateLogger("SoftDeleteFacility");

        // Pre-check: block if the facility has reports in progress (report status Pending with the end-of-period
        // job run). Deleting a facility is a soft delete, like cleaning up a report, and a report in progress is
        // never cleaned up. If the check cannot be made the delete is refused: going ahead unchecked could delete
        // a report in progress. The Report service checks again when it deletes the reports.
        try
        {
            using var activeResponse = await reportService.GetActiveReportSchedulesAsync(context.User, facilityId, context.RequestAborted);
            if (!activeResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Soft-delete refused for facility {FacilityId}: the check for reports in progress returned {StatusCode}", facilityId.SanitizeForLog(), activeResponse.StatusCode);
                return ProblemDetailsExtension.UserFacingProblem(
                    "This tenant was not soft-deleted because its reports could not be checked for any still in progress. Please try again.",
                    StatusCodes.Status502BadGateway);
            }

            var body = await activeResponse.Content.ReadAsStringAsync(context.RequestAborted);
            var schedules = JsonSerializer.Deserialize<JsonElement>(body);
            if (schedules.ValueKind == JsonValueKind.Array && schedules.GetArrayLength() > 0)
            {
                logger.LogWarning("Soft-delete blocked for facility {FacilityId}: {Count} report(s) currently running", facilityId.SanitizeForLog(), schedules.GetArrayLength());
                return Results.Problem(
                    $"This tenant cannot be soft-deleted because there are {schedules.GetArrayLength()} report(s) currently in progress. Please wait for all reports to complete before trying again.",
                    statusCode: StatusCodes.Status409Conflict);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception checking active report schedules for facility {FacilityId}", facilityId.SanitizeForLog());
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
        }

        // Step 1: Soft-delete the tenant — gating operation, no roll back needed if this fails
        HttpResponseMessage tenantResponse;
        try
        {
            tenantResponse = await tenantService.SoftDeleteFacilityAsync(context.User, facilityId, context.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception soft-deleting tenant for facility {FacilityId}", facilityId.SanitizeForLog());
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
        }

        // Each response is assigned inside a try that covers only the call, so it is disposed through an alias.
        using var tenantResponseScope = tenantResponse;

        if (!tenantResponse.IsSuccessStatusCode)
        {
            var tenantDetail = await ReadDetailAsync(tenantResponse, context.RequestAborted);
            logger.LogWarning("Tenant soft-delete failed for facility {FacilityId} with status {StatusCode}", facilityId.SanitizeForLog(), tenantResponse.StatusCode);
            return ProblemDetailsExtension.UserFacingProblem(tenantDetail ?? "Failed to soft-delete tenant.", (int)tenantResponse.StatusCode);
        }

        // Step 2: Soft-delete report schedules — roll back step 1 if this fails
        HttpResponseMessage reportResponse;
        try
        {
            reportResponse = await reportService.SoftDeleteReportSchedulesAsync(context.User, facilityId, context.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception soft-deleting report schedules for facility {FacilityId} — rolling back step 1", facilityId.SanitizeForLog());
            await RollbackTenantAsync(tenantService, context, facilityId, logger);
            return ProblemDetailsExtension.UserFacingProblem("Failed to soft-delete report schedules. Tenant soft-delete has been rolled back.", StatusCodes.Status500InternalServerError);
        }

        using var reportResponseScope = reportResponse;
        if ((int)reportResponse.StatusCode == StatusCodes.Status409Conflict)
        {
            // The Report service refused: a report is in progress (one may have started since the pre-check) or
            // has no report status. It changed nothing, so only the tenant is rolled back, and its reason is passed on.
            var refusal = await ReadDetailAsync(reportResponse, context.RequestAborted);
            logger.LogWarning("Report schedule soft-delete refused for facility {FacilityId} — rolling back step 1", facilityId.SanitizeForLog());
            await RollbackTenantAsync(tenantService, context, facilityId, logger);
            return ProblemDetailsExtension.UserFacingProblem(
                (refusal ?? "The reports of this tenant cannot be soft-deleted.") + " Tenant soft-delete has been rolled back.",
                StatusCodes.Status409Conflict);
        }

        if (!reportResponse.IsSuccessStatusCode)
        {
            logger.LogWarning("Report schedule soft-delete failed for facility {FacilityId} with status {StatusCode} — rolling back step 1", facilityId.SanitizeForLog(), reportResponse.StatusCode);
            await RollbackTenantAsync(tenantService, context, facilityId, logger);
            return ProblemDetailsExtension.UserFacingProblem("Failed to soft-delete report schedules. Tenant soft-delete has been rolled back.", StatusCodes.Status500InternalServerError);
        }

        // Step 3: Soft-delete DA logs — roll back steps 1 and 2 if this fails
        HttpResponseMessage daResponse;
        try
        {
            daResponse = await dataAcquisitionService.SoftDeleteLogsAsync(context.User, facilityId, context.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception soft-deleting acquisition logs for facility {FacilityId} — rolling back steps 1 and 2", facilityId.SanitizeForLog());
            await RollbackReportSchedulesAsync(reportService, context, facilityId, logger);
            await RollbackTenantAsync(tenantService, context, facilityId, logger);
            return ProblemDetailsExtension.UserFacingProblem("Failed to soft-delete acquisition logs. All previous steps have been rolled back.", StatusCodes.Status500InternalServerError);
        }

        using var daResponseScope = daResponse;
        if (!daResponse.IsSuccessStatusCode)
        {
            logger.LogWarning("Acquisition log soft-delete failed for facility {FacilityId} with status {StatusCode} — rolling back steps 1 and 2", facilityId.SanitizeForLog(), daResponse.StatusCode);
            await RollbackReportSchedulesAsync(reportService, context, facilityId, logger);
            await RollbackTenantAsync(tenantService, context, facilityId, logger);
            return ProblemDetailsExtension.UserFacingProblem("Failed to soft-delete acquisition logs. All previous steps have been rolled back.", StatusCodes.Status500InternalServerError);
        }

        // Step 4: Delete Census cron jobs — roll back steps 1, 2 and 3 if this fails
        HttpResponseMessage censusResponse;
        try
        {
            censusResponse = await censusService.DeleteCensusJobsAsync(context.User, facilityId, context.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception deleting census jobs for facility {FacilityId} — rolling back steps 1, 2 and 3", facilityId.SanitizeForLog());
            await RollbackAcquisitionLogsAsync(dataAcquisitionService, context, facilityId, logger);
            await RollbackReportSchedulesAsync(reportService, context, facilityId, logger);
            await RollbackTenantAsync(tenantService, context, facilityId, logger);
            return ProblemDetailsExtension.UserFacingProblem("Failed to delete census jobs. All previous steps have been rolled back.", StatusCodes.Status500InternalServerError);
        }

        using var censusResponseScope = censusResponse;
        if (!censusResponse.IsSuccessStatusCode)
        {
            logger.LogWarning("Census job deletion failed for facility {FacilityId} with status {StatusCode} — rolling back steps 1, 2 and 3", facilityId.SanitizeForLog(), censusResponse.StatusCode);
            await RollbackAcquisitionLogsAsync(dataAcquisitionService, context, facilityId, logger);
            await RollbackReportSchedulesAsync(reportService, context, facilityId, logger);
            await RollbackTenantAsync(tenantService, context, facilityId, logger);
            return ProblemDetailsExtension.UserFacingProblem("Failed to delete census jobs. All previous steps have been rolled back.", StatusCodes.Status500InternalServerError);
        }

        // Step 5: Remove the facility's cached resources. Removal cannot be undone, so it waits until nothing
        // above can still roll the delete back. It is cleanup, not part of the delete: a failure here is logged
        // and the cache's own expiry removes the entries.
        await PurgeResourceCacheAsync(dataAcquisitionService, context, facilityId, logger);

        return Results.Ok(new FacilitySoftDeleteResult
        {
            FacilityId = facilityId,
            TenantDeleted = true,
            ReportSchedulesDeleted = true,
            AcquisitionLogsDeleted = true,
            CensusJobsDeleted = true
        });
    }

    // A read that fails or is cancelled gives no detail; the caller still rolls back and answers.
    private static async Task<string?> ReadDetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var json = JsonSerializer.Deserialize<JsonElement>(body);
            return json.TryGetProperty("detail", out var detail) ? detail.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task PurgeResourceCacheAsync(DataAcquisitionService dataAcquisitionService, HttpContext context, string facilityId, ILogger logger)
    {
        try
        {
            using var response = await dataAcquisitionService.PurgeResourceCacheAsync(context.User, facilityId, context.RequestAborted);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("Resource cache purge was not queued for facility {FacilityId} (status {StatusCode}); the cached resources are left to expire", facilityId.SanitizeForLog(), response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Resource cache purge request failed for facility {FacilityId}; the cached resources are left to expire", facilityId.SanitizeForLog());
        }
    }

    private static async Task RollbackTenantAsync(TenantService tenantService, HttpContext context, string facilityId, ILogger logger)
    {
        try
        {
            using var response = await tenantService.RestoreFacilityAsync(context.User, facilityId, context.RequestAborted);
            if (!response.IsSuccessStatusCode)
                logger.LogError("Rollback failed: could not restore tenant for facility {FacilityId} (status {StatusCode})", facilityId.SanitizeForLog(), response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Rollback failed: exception restoring tenant for facility {FacilityId}", facilityId.SanitizeForLog());
        }
    }

    private static async Task RollbackReportSchedulesAsync(ReportService reportService, HttpContext context, string facilityId, ILogger logger)
    {
        try
        {
            using var response = await reportService.RestoreReportSchedulesAsync(context.User, facilityId, context.RequestAborted);
            if (!response.IsSuccessStatusCode)
                logger.LogError("Rollback failed: could not restore report schedules for facility {FacilityId} (status {StatusCode})", facilityId.SanitizeForLog(), response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Rollback failed: exception restoring report schedules for facility {FacilityId}", facilityId.SanitizeForLog());
        }
    }

    private static async Task RollbackAcquisitionLogsAsync(DataAcquisitionService dataAcquisitionService, HttpContext context, string facilityId, ILogger logger)
    {
        try
        {
            using var response = await dataAcquisitionService.RestoreLogsAsync(context.User, facilityId, context.RequestAborted);
            if (!response.IsSuccessStatusCode)
                logger.LogError("Rollback failed: could not restore acquisition logs for facility {FacilityId} (status {StatusCode})", facilityId.SanitizeForLog(), response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Rollback failed: exception restoring acquisition logs for facility {FacilityId}", facilityId.SanitizeForLog());
        }
    }
}
