namespace LantanaGroup.Link.DataAcquisition.Domain.Settings;

/// <summary>
/// FHIR <c>_count</c> (result page size). This is not filter-ID chunking
/// (<c>ResourceIdsParameter.Paged</c>).
/// </summary>
public class FhirSearchSettings
{
    public const string SectionName = "FhirSearch";
    public const int DefaultPageSize = 100;

    /// <summary>
    /// Default for <see cref="MaxQueryStringLength"/>. It stays under the 2,048-character limit that many web
    /// servers put on a query string.
    /// </summary>
    public const int DefaultMaxQueryStringLength = 1900;

    /// <summary>
    /// Result page size sent as FHIR <c>_count</c> when the query does not already set one.
    /// Values less than 1 fall back to <see cref="DefaultPageSize"/>.
    /// </summary>
    public int PageSize { get; set; } = DefaultPageSize;

    /// <summary>
    /// The longest query string, after URL encoding, that a GET search sends. Longer lists of ids are split
    /// into more requests. Values less than 1 fall back to <see cref="DefaultMaxQueryStringLength"/>.
    /// See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    public int MaxQueryStringLength { get; set; } = DefaultMaxQueryStringLength;

    /// <summary>
    /// Returns <see cref="PageSize"/>, or <see cref="DefaultPageSize"/> when it is less than 1.
    /// </summary>
    public int ResolvePageSize() => PageSize > 0 ? PageSize : DefaultPageSize;

    /// <summary>
    /// Returns <see cref="MaxQueryStringLength"/>, or <see cref="DefaultMaxQueryStringLength"/> when it is less than 1.
    /// </summary>
    public int ResolveMaxQueryStringLength() =>
        MaxQueryStringLength > 0 ? MaxQueryStringLength : DefaultMaxQueryStringLength;
}
