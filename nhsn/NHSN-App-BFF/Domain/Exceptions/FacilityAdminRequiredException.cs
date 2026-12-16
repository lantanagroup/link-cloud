namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

// The caller is authenticated for the facility but is not a FACADMIN, and the operation changes the
// facility's configuration. Interim enforcement for open decision D2: checked in the service, not
// through a policy.
public class FacilityAdminRequiredException : Exception
{
    public FacilityAdminRequiredException(string facilityId)
        : base($"FACADMIN is required to change onboarding configuration for facility {facilityId}.")
    {
        FacilityId = facilityId;
    }

    public string FacilityId { get; }
}
