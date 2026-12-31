using System.Diagnostics;
using System.Text.Json;
using Hl7.Fhir.Model;
using LantanaGroup.Link.Shared.Application.SerDes;

namespace LantanaGroup.Link.Shared.Application.Services.ResourceCache;

/// <summary>
/// Parses the resources the caches hold, and can add up the time that takes. A cache read mixes it with waiting for
/// Redis or blob storage, so the caller cannot time it.
/// </summary>
public static class CachedResourceParser
{
    private static readonly AsyncLocal<ParseTime?> Current = new();

    /// <summary>
    /// Adds up the time spent parsing in this asynchronous flow until the result is disposed.
    /// </summary>
    public static ParseTime Measure()
    {
        return Current.Value = new ParseTime();
    }

    internal static DomainResource? Parse(string? json)
    {
        var time = Current.Value;
        if (time is null)
        {
            return Deserialize(json);
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            return Deserialize(json);
        }
        finally
        {
            time.Elapsed += Stopwatch.GetElapsedTime(started);
        }
    }

    private static DomainResource? Deserialize(string? json)
    {
        return JsonSerializer.Deserialize<DomainResource>(json!, LinkFhirSerializerOptions.ForFhirLenientSerialization);
    }

    public sealed class ParseTime : IDisposable
    {
        public TimeSpan Elapsed { get; internal set; }

        public void Dispose()
        {
            Current.Value = null;
        }
    }
}
