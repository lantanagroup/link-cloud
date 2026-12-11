namespace LantanaGroup.Link.Shared.Application.Services.Security;

/// <summary>
/// A host was refused because it resolves to an internal address.
/// </summary>
public class InternalAddressException : Exception
{
    public InternalAddressException() : base("The host resolves to an internal address.")
    {
    }
}
