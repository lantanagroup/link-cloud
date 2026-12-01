namespace LantanaGroup.Link.Shared.Application.Error.Exceptions;

/// <summary>
/// Tenant answered 404: it has no facility with the requested id. Derives from
/// <see cref="InvalidOperationException"/>, which callers caught for a 404 before this type existed.
/// </summary>
public class TenantFacilityNotFoundException : InvalidOperationException
{
    /// <summary>
    /// Creates the exception with the message describing which facility was not found.
    /// </summary>
    public TenantFacilityNotFoundException(string message) : base(message)
    {
    }
}
