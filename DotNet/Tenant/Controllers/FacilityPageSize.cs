namespace LantanaGroup.Link.Tenant.Controllers;

/// <summary>
/// Bounds <c>GET /api/Facility</c> page size. A missing or non-positive size uses the default.
/// A larger request is clamped. The call still succeeds.
/// </summary>
public static class FacilityPageSize
{
    public const int Default = 10;
    public const int Maximum = 100;

    public static int Clamp(int pageSize) =>
        pageSize < 1 ? Default : pageSize > Maximum ? Maximum : pageSize;
}
