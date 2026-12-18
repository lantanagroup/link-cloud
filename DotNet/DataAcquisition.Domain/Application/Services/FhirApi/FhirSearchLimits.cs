namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi;

/// <summary>
/// Caps how many <em>filter</em> IDs (encounter, _id, …) go on one FHIR search.
/// This is not result paging: 68 encounter IDs means "ServiceRequests for these
/// 68 encounters," and each encounter may return many resources. Result pages
/// are controlled separately with <c>_count</c>.
/// </summary>
public static class FhirSearchLimits
{
    public const int MaxIdsPerParameter = 100;

    // The FHIR client URL-encodes each key and value, so a comma between ids costs three characters (%2C).
    private static readonly int EncodedSeparatorLength = Uri.EscapeDataString(",").Length;

    /// <summary>
    /// The length of one <c>key=value</c> parameter after URL encoding, as the FHIR client puts it in a query
    /// string. A parameter without <c>=</c> is measured as a key alone.
    /// </summary>
    public static int EncodedLength(string parameter)
    {
        var parts = SplitKeyValue(parameter);
        if (parts == null)
        {
            return Uri.EscapeDataString(parameter).Length;
        }

        return Uri.EscapeDataString(parts.Value.Key).Length + 1 + Uri.EscapeDataString(parts.Value.Value).Length;
    }

    /// <summary>
    /// The length of a query string built from <paramref name="parameters"/>, after URL encoding and with an
    /// <c>&amp;</c> between parameters.
    /// </summary>
    public static int EncodedQueryLength(IReadOnlyList<string> parameters)
    {
        if (parameters.Count == 0)
        {
            return 0;
        }

        return parameters.Sum(EncodedLength) + parameters.Count - 1;
    }

    /// <summary>
    /// Cuts <paramref name="values"/> into batches, in order. A batch holds at most <paramref name="maxValues"/>
    /// values, and the values joined by commas are at most <paramref name="maxEncodedLength"/> characters after
    /// URL encoding. A value that is longer than the limit by itself goes in a batch of its own.
    /// See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    public static List<string[]> ChunkByEncodedLength(IReadOnlyList<string> values,
        int maxValues,
        int maxEncodedLength)
    {
        if (maxValues < 1)
        {
            maxValues = int.MaxValue;
        }

        var batches = new List<string[]>();
        var current = new List<string>();
        var currentLength = 0;
        foreach (var value in values)
        {
            var valueLength = Uri.EscapeDataString(value).Length;
            var lengthWithValue = current.Count == 0
                ? valueLength
                : currentLength + EncodedSeparatorLength + valueLength;

            if (current.Count > 0 && (current.Count >= maxValues || lengthWithValue > maxEncodedLength))
            {
                batches.Add(current.ToArray());
                current.Clear();
                lengthWithValue = valueLength;
            }

            current.Add(value);
            currentLength = lengthWithValue;
        }

        if (current.Count > 0)
        {
            batches.Add(current.ToArray());
        }

        return batches;
    }

    /// <summary>
    /// If any query parameter value has more than <paramref name="maxIds"/>
    /// comma-separated tokens, split every oversized parameter into chunks and
    /// return the cartesian product of those chunks (FHIR ANDs distinct params).
    /// Other parameters are copied onto every batch.
    /// When <paramref name="maxQueryStringLength"/> is greater than 0, a batch whose encoded query string is
    /// longer than that is split again on its longest comma-separated parameter.
    /// A parameter that splitting would change, such as <c>_sort</c>, stays whole.
    /// See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    public static List<List<string>> SplitOversizedIdParameters(
        IReadOnlyList<string>? queryParameters,
        int maxIds = MaxIdsPerParameter,
        int maxQueryStringLength = 0)
    {
        var batches = SplitByCount(queryParameters, maxIds);
        if (maxQueryStringLength < 1)
        {
            return batches;
        }

        return batches
            .SelectMany(batch => SplitByLength(batch, maxQueryStringLength))
            .ToList();
    }

    private static List<List<string>> SplitByCount(IReadOnlyList<string>? queryParameters, int maxIds)
    {
        if (maxIds < 1)
            maxIds = MaxIdsPerParameter;

        var parameters = queryParameters?.ToList() ?? [];
        if (parameters.Count == 0)
            return [[]];

        var oversized = new List<(int Index, string Key, string[] Tokens)>();
        for (var i = 0; i < parameters.Count; i++)
        {
            var list = SplitListParameter(parameters[i]);
            if (list != null && list.Value.Values.Length > maxIds)
            {
                oversized.Add((i, list.Value.Key, list.Value.Values));
            }
        }

        if (oversized.Count == 0)
            return [parameters];

        var batches = new List<List<string>> { parameters };
        foreach (var (index, key, tokens) in oversized)
        {
            var next = new List<List<string>>();
            foreach (var batch in batches)
            {
                foreach (var chunk in tokens.Chunk(maxIds))
                {
                    var copy = new List<string>(batch);
                    copy[index] = $"{key}={string.Join(',', chunk)}";
                    next.Add(copy);
                }
            }

            batches = next;
        }

        return batches;
    }

    private static IEnumerable<List<string>> SplitByLength(List<string> batch, int maxQueryStringLength)
    {
        var queryLength = EncodedQueryLength(batch);
        if (queryLength <= maxQueryStringLength)
        {
            yield return batch;
            yield break;
        }

        var index = -1;
        var longestLength = 0;
        var key = string.Empty;
        string[] values = [];
        for (var i = 0; i < batch.Count; i++)
        {
            var list = SplitListParameter(batch[i]);
            if (list == null || list.Value.Values.Length < 2)
            {
                continue;
            }

            var length = EncodedLength(batch[i]);
            if (length > longestLength)
            {
                index = i;
                longestLength = length;
                (key, values) = list.Value;
            }
        }

        // Nothing left to split: send the request as it is.
        if (index < 0)
        {
            yield return batch;
            yield break;
        }

        var valueBudget = maxQueryStringLength - (queryLength - longestLength) - Uri.EscapeDataString(key).Length - 1;
        foreach (var chunk in ChunkByEncodedLength(values, int.MaxValue, valueBudget))
        {
            var copy = new List<string>(batch);
            copy[index] = $"{key}={string.Join(',', chunk)}";
            foreach (var splitBatch in SplitByLength(copy, maxQueryStringLength))
            {
                yield return splitBatch;
            }
        }
    }

    /// <summary>
    /// The key and the comma-separated values of <paramref name="parameter"/>, or null when separate requests
    /// for parts of the list would not find the same resources as one request.
    /// See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    private static (string Key, string[] Values)? SplitListParameter(string parameter)
    {
        var parts = SplitKeyValue(parameter);
        if (parts == null)
        {
            return null;
        }

        var (key, value) = parts.Value;
        var isResultParameter = key.StartsWith('_') && key != "_id";
        var isNegated = key.Contains(":not", StringComparison.Ordinal);
        var hasEscapedCharacter = value.Contains('\\');
        if (isResultParameter || isNegated || hasEscapedCharacter)
        {
            return null;
        }

        return (key, value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static (string Key, string Value)? SplitKeyValue(string parameter)
    {
        var separator = parameter.IndexOf('=');
        if (separator <= 0 || separator == parameter.Length - 1)
            return null;

        return (parameter[..separator], parameter[(separator + 1)..]);
    }
}
