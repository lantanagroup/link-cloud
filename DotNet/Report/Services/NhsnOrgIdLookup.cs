using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;

namespace LantanaGroup.Link.Report.Services;

/// <summary>
/// Looks up the value a new report's folder is named after: the facility's NHSN org id, or its
/// facility id when the org id is not set.
/// </summary>
public static class NhsnOrgIdLookup
{
    /// <summary>
    /// Returns the facility's NHSN org id, or the facility id when it has none or Tenant does not know
    /// the facility. Any other failure to reach Tenant propagates, so the caller retries rather than
    /// naming the folder after a value that may be wrong.
    /// </summary>
    /// <param name="tenantApiService">The Tenant client.</param>
    /// <param name="facilityId">The report's facility id.</param>
    /// <param name="logger">Receives a warning when Tenant does not know the facility.</param>
    /// <param name="cancellationToken">Forwarded to the Tenant call.</param>
    /// <returns>The value to name the report's folder after.</returns>
    public static async Task<string> ResolveAsync(ITenantApiService tenantApiService,
                                                  string facilityId,
                                                  ILogger logger,
                                                  CancellationToken cancellationToken)
    {
        try
        {
            var facility = await tenantApiService.GetFacilityConfig(facilityId, cancellationToken);

            return NhsnOrgIdResolver.Resolve(facility?.NhsnOrgId, facilityId);
        }
        catch (TenantFacilityNotFoundException)
        {
            // Before the org id existed, report creation did not depend on Tenant at all, so a missing
            // facility keeps today's facility id naming.
            logger.LogWarning("Tenant has no config for facility {FacilityId}; " +
                              "naming the report folder after the facility id.",
                facilityId.SanitizeForLog());

            return facilityId;
        }
    }
}
