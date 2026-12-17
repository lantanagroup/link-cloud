namespace LantanaGroup.Link.Sdk.ApiClient;

/// <summary>
/// The answer for a client method whose service route this repository does not have yet. No request
/// is sent; callers see a 501 and handle it as a failed call, so nothing reads as real data.
/// </summary>
internal static class LinkApiNotImplemented
{
    private const int NotImplementedStatusCode = 501;

    public static Task<LinkApiResponse> Response(string method, string route) =>
        Task.FromResult(new LinkApiResponse
        {
            StatusCode = NotImplementedStatusCode,
            RawBody = Detail(route),
            RequestMethod = method,
            RequestUrl = route
        });

    public static Task<LinkApiResponse<T>> Response<T>(string method, string route) =>
        Task.FromResult(new LinkApiResponse<T>
        {
            StatusCode = NotImplementedStatusCode,
            RawBody = Detail(route),
            RequestMethod = method,
            RequestUrl = route
        });

    private static string Detail(string route) => $"{route} is not served by this version of Link.";
}
