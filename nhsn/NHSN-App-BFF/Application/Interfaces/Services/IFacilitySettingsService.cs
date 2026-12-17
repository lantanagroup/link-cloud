using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

/// <summary>
/// The settings that belong to the caller's facility rather than to an onboarding task: its EHR
/// vendor and its display name. Changed from the header of the Dashboard and every onboarding screen.
/// Facility comes from the token, so no method takes one.
/// </summary>
/// <remarks>
/// Neither takes If-Match or changes a task row's RowVersion. Both run under the facility write lock,
/// and once Facility Details is complete both write Tenant at once and provision the measure
/// enrollment again, because a Tenant save can withdraw it; a Tenant failure (502) changes nothing.
/// </remarks>
public interface IFacilitySettingsService
{
    /// <summary>
    /// Sets the facility's EHR vendor, which makes Facility Details available. Writes it to Tenant
    /// at once when Facility Details is complete (otherwise on its completion), and when it replaces
    /// a different vendor, resets the Complete tasks that depend on it for re-check.
    /// </summary>
    /// <remarks>
    /// An undefined value is refused with 422 <c>invalidOption</c>. Choosing the vendor it already
    /// has changes nothing.
    /// </remarks>
    Task<OnboardingTasksResponse> SelectVendorAsync(EhrVendor vendor, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renames the facility. The name is stored on the facility row, returned by /userinfo in place
    /// of the token's name, and written to Tenant at once when Facility Details is complete
    /// (otherwise Facility Details sends it when it completes).
    /// </summary>
    /// <remarks>
    /// Trimmed, required, at most 100 characters and free of angle brackets, control and format
    /// characters (422 otherwise; null counts as empty). Changes no task and resets nothing.
    /// Renaming to the name already shown changes nothing.
    /// </remarks>
    Task RenameFacilityAsync(string? facilityName, CancellationToken cancellationToken = default);
}
