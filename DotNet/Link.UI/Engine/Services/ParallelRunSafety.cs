using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LantanaGroup.Automation.Generation;
using LantanaGroup.Link.Automation.Link.Configuration;

namespace Automation.UI.Services;

/// <summary>
/// Keeps concurrent report runs on one EHR from destroying each other's work.
/// An EHR is the normalized FHIR base URL. Each run still gets its own facility
/// from <see cref="RunOrganizationIdAllocator"/>.
/// </summary>
internal static class ParallelRunSafety
{
    public const string MetricsRunBlockedMessage =
        "A Metrics run is already in progress. Metrics runs share Prometheus data, so this one cannot start until that run finishes.";

    /// <summary>
    /// Metrics runs read process-wide Prometheus series. A second one would mix
    /// those series with the first. Any other report run is allowed.
    /// </summary>
    public static bool BlocksMetricsStart(bool startingMetricsRun, bool anotherMetricsRunIsOngoing)
        => startingMetricsRun && anotherMetricsRunIsOngoing;

    /// <summary>
    /// Resource paths this run may expunge. A path another ongoing run on the same
    /// EHR still claims stays on the server.
    /// </summary>
    public static IReadOnlyList<string> PathsSafeToExpunge(
        IEnumerable<string> createdPaths,
        IEnumerable<string> heldByOtherRuns)
    {
        ArgumentNullException.ThrowIfNull(createdPaths);
        ArgumentNullException.ThrowIfNull(heldByOtherRuns);
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in heldByOtherRuns)
        {
            var canonical = FhirResourcePath.Canonical(path);
            if (canonical != null)
                held.Add(canonical);
        }

        return createdPaths
            .Where(path =>
            {
                if (string.IsNullOrWhiteSpace(path))
                    return false;
                var canonical = FhirResourcePath.Canonical(path);
                return canonical == null || !held.Contains(canonical);
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// True when <paramref name="facilityId"/> is the facility of some other ongoing run.
    /// Mapping and service cleanup for that id would delete the other run's rows.
    /// </summary>
    public static bool FacilityIsHeldByAnotherRun(
        string? facilityId,
        IEnumerable<string> facilitiesHeldByOtherRuns)
    {
        ArgumentNullException.ThrowIfNull(facilitiesHeldByOtherRuns);
        if (string.IsNullOrWhiteSpace(facilityId))
            return false;

        return facilitiesHeldByOtherRuns.Any(id =>
            !string.IsNullOrWhiteSpace(id) && string.Equals(id, facilityId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Patient ids for the live census pool. Bundle imports have already been
    /// rewritten onto this run's tag, so the pool must use those ids. The saved
    /// scenario still carries the original id, and admitting that id would publish
    /// a patient this run did not upload.
    /// </summary>
    public static IReadOnlyList<string> PatientIdsAfterIsolate(IEnumerable<ImportedPatientInput> isolatedImports)
    {
        ArgumentNullException.ThrowIfNull(isolatedImports);
        return isolatedImports
            .Where(imported => !string.IsNullOrWhiteSpace(imported.PatientId))
            .Select(imported => imported.PatientId.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }
}

/// <summary>
/// Identity of one EHR endpoint: the normalized FHIR base URL. Credentials are
/// not part of the key. The same URL is one EHR even when two runs authenticate
/// as different clients, so one run's cleanup cannot remove the other's resources.
/// </summary>
internal static class EhrEndpointIdentity
{
    public static string From(AutomationConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return From(config.FhirServerBase);
    }

    public static string From(string? fhirServerBase) => Normalize(fhirServerBase);

    private static string Normalize(string? fhirServerBase)
    {
        var trimmed = (fhirServerBase ?? string.Empty).Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return trimmed;

        return uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.Unescaped)
            .TrimEnd('/');
    }
}

/// <summary>
/// Gives one run its own copy of an imported bundle's logical ids. Two runs that
/// upload the same bundle to the same EHR then create different resources, and
/// one run's expunge cannot reach the other's.
/// Existing-id imports are left as they are: those resources were already on the
/// server and this run does not create them.
/// </summary>
internal static class ImportedResourceRunScope
{
    public const int MaxLogicalIdLength = 64;

    public static string RunTag(Guid runId) => runId.ToString("N");

    public static string ScopeLogicalId(string runTag, string originalId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runTag);
        ArgumentException.ThrowIfNullOrWhiteSpace(originalId);
        var prefixed = runTag + "-" + originalId;
        if (IsLegalLogicalId(prefixed))
            return prefixed;

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(originalId)))[..12].ToLowerInvariant();
        return runTag + "-" + hash;
    }

    /// <summary>
    /// Rewrites a bundle import onto <paramref name="runTag"/>. Returns the
    /// resource paths (<c>Type/id</c>) this run now uses.
    /// </summary>
    public static IReadOnlyList<string> Isolate(ImportedPatientInput input, string runTag, string? fhirBaseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Source != ImportedPatientSource.Bundle || string.IsNullOrWhiteSpace(input.BundleJson))
            return ResourcePaths(input);

        JsonObject root;
        try
        {
            if (JsonNode.Parse(input.BundleJson) is not JsonObject parsed)
                throw new InvalidOperationException("Imported bundle JSON must be an object.");
            root = parsed;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Imported bundle JSON could not be read.", ex);
        }

        var originals = new List<(string Type, string Id)>();
        CollectResources(root, originals);
        var oldPathToNewPath = BuildPathMap(runTag, originals);
        var ownedAbsolute = OwnedAbsoluteUrls(root, oldPathToNewPath, fhirBaseUrl);
        RewriteNode(root, oldPathToNewPath, ReplacementTokens(oldPathToNewPath), ownedAbsolute, fhirBaseUrl);
        if (originals.Count == 0)
            return ResourcePaths(input);

        input.BundleJson = root.ToJsonString();
        input.PreLoadedEntries = null;

        var patientPath = "Patient/" + input.PatientId.Trim();
        if (oldPathToNewPath.TryGetValue(patientPath, out var newPatientPath))
        {
            input.PatientId = newPatientPath["Patient/".Length..];
        }
        else if (string.IsNullOrWhiteSpace(input.PatientId))
        {
            var firstPatient = oldPathToNewPath.FirstOrDefault(pair =>
                pair.Key.StartsWith("Patient/", StringComparison.Ordinal));
            if (!string.IsNullOrEmpty(firstPatient.Value))
                input.PatientId = firstPatient.Value["Patient/".Length..];
        }

        return oldPathToNewPath.Values.Distinct(StringComparer.Ordinal).ToList();
    }

    private static Dictionary<string, string> ReplacementTokens(IReadOnlyDictionary<string, string> oldPathToNewPath)
    {
        var tokens = new Dictionary<string, string>(oldPathToNewPath, StringComparer.Ordinal);
        foreach (var (oldPath, newPath) in oldPathToNewPath)
        {
            var oldId = oldPath[(oldPath.IndexOf('/') + 1)..];
            var newId = newPath[(newPath.IndexOf('/') + 1)..];
            tokens.TryAdd("#" + oldId, "#" + newId);
        }

        return tokens;
    }

    public static IReadOnlyList<string> ResourcePaths(ImportedPatientInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.PreLoadedEntries is { Count: > 0 })
        {
            return input.PreLoadedEntries
                .Select(entry => entry?.Resource)
                .Where(resource => resource != null
                    && !string.IsNullOrWhiteSpace(resource.TypeName)
                    && !string.IsNullOrWhiteSpace(resource.Id))
                .Select(resource => resource!.TypeName + "/" + resource.Id)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        if (input.Source == ImportedPatientSource.ExistingId && !string.IsNullOrWhiteSpace(input.PatientId))
            return ["Patient/" + input.PatientId.Trim()];

        return [];
    }

    private static Dictionary<string, string> BuildPathMap(string runTag, List<(string Type, string Id)> originals)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var usedNewPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (type, id) in originals)
        {
            var oldPath = type + "/" + id;
            if (map.ContainsKey(oldPath))
                continue;

            var newId = ScopeLogicalId(runTag, id);
            var newPath = type + "/" + newId;
            var suffix = 2;
            while (!usedNewPaths.Add(newPath))
            {
                if (suffix > 100)
                    throw new InvalidOperationException($"Could not give {oldPath} a run-scoped id.");

                var disambiguated = newId + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!IsLegalLogicalId(disambiguated))
                    disambiguated = ScopeLogicalId(runTag, id + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture));
                newPath = type + "/" + disambiguated;
                suffix++;
            }

            map[oldPath] = newPath;
        }

        return map;
    }

    private static void CollectResources(JsonNode? node, List<(string Type, string Id)> found)
    {
        switch (node)
        {
            case JsonObject obj:
                var type = StringProperty(obj, "resourceType");
                var id = StringProperty(obj, "id");
                if (!string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(id))
                    found.Add((type, id));
                foreach (var property in obj)
                    CollectResources(property.Value, found);
                break;
            case JsonArray array:
                foreach (var item in array)
                    CollectResources(item, found);
                break;
        }
    }

    /// <summary>
    /// Absolute fullUrls of resources in this bundle. An absolute reference is
    /// rewritten only when it is one of these. The same Type/id on another
    /// server is a different resource and stays as it was.
    /// </summary>
    private static Dictionary<string, string> OwnedAbsoluteUrls(
        JsonNode? node,
        IReadOnlyDictionary<string, string> oldPathToNewPath,
        string? fhirBaseUrl)
    {
        var owned = new Dictionary<string, string>(StringComparer.Ordinal);
        string? normalizedBase = null;
        if (!string.IsNullOrWhiteSpace(fhirBaseUrl)
            && Uri.TryCreate(fhirBaseUrl.Trim(), UriKind.Absolute, out _))
        {
            normalizedBase = fhirBaseUrl.Trim().TrimEnd('/');
        }

        CollectOwnedAbsolute(node, oldPathToNewPath, normalizedBase, owned);
        return owned;
    }

    private static void CollectOwnedAbsolute(
        JsonNode? node,
        IReadOnlyDictionary<string, string> oldPathToNewPath,
        string? normalizedBase,
        Dictionary<string, string> owned)
    {
        switch (node)
        {
            case JsonObject obj:
                var fullUrl = StringProperty(obj, "fullUrl");
                if (IsAbsoluteReference(fullUrl) && obj["resource"] is JsonObject resource)
                {
                    var type = StringProperty(resource, "resourceType");
                    var id = StringProperty(resource, "id");
                    if (!string.IsNullOrEmpty(type)
                        && !string.IsNullOrEmpty(id)
                        && oldPathToNewPath.TryGetValue(type + "/" + id, out var newPath))
                    {
                        var versionless = Versionless(fullUrl!).TrimEnd('/');
                        var oldTail = "/" + type + "/" + id;
                        if (versionless.EndsWith(oldTail, StringComparison.Ordinal))
                        {
                            var newId = newPath[(type.Length + 1)..];
                            owned[versionless] = normalizedBase is not null
                                ? normalizedBase + "/" + newPath
                                : versionless[..^id.Length] + newId;
                        }
                    }
                }

                foreach (var property in obj)
                    CollectOwnedAbsolute(property.Value, oldPathToNewPath, normalizedBase, owned);
                break;
            case JsonArray array:
                foreach (var item in array)
                    CollectOwnedAbsolute(item, oldPathToNewPath, normalizedBase, owned);
                break;
        }
    }

    private static void RewriteNode(
        JsonNode? node,
        IReadOnlyDictionary<string, string> oldPathToNewPath,
        IReadOnlyDictionary<string, string> replacementTokens,
        IReadOnlyDictionary<string, string> ownedAbsolute,
        string? fhirBaseUrl)
    {
        switch (node)
        {
            case JsonObject obj:
                var type = StringProperty(obj, "resourceType");
                var id = StringProperty(obj, "id");
                if (!string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(id)
                    && oldPathToNewPath.TryGetValue(type + "/" + id, out var newPath))
                {
                    obj["id"] = newPath[(type.Length + 1)..];
                }

                ReplaceStringProperty(obj, "reference", replacementTokens, ownedAbsolute, fhirBaseUrl);
                ReplaceStringProperty(obj, "fullUrl", replacementTokens, ownedAbsolute, fhirBaseUrl);
                NormalizeRequest(obj, oldPathToNewPath, replacementTokens, ownedAbsolute, fhirBaseUrl);

                foreach (var property in obj.ToList())
                    RewriteNode(property.Value, oldPathToNewPath, replacementTokens, ownedAbsolute, fhirBaseUrl);
                break;
            case JsonArray array:
                foreach (var item in array)
                    RewriteNode(item, oldPathToNewPath, replacementTokens, ownedAbsolute, fhirBaseUrl);
                break;
        }
    }

    /// <summary>
    /// A conditional create or update names a search, not this run's id.
    /// A POST of a resource that already has an id would let the server assign
    /// a different one, so references to the scoped id would miss. Both become
    /// an unconditional PUT of the scoped resource. A conditional entry with no
    /// resource id is rejected. A POST with no id stays a POST.
    /// </summary>
    private static void NormalizeRequest(
        JsonObject obj,
        IReadOnlyDictionary<string, string> oldPathToNewPath,
        IReadOnlyDictionary<string, string> replacementTokens,
        IReadOnlyDictionary<string, string> ownedAbsolute,
        string? fhirBaseUrl)
    {
        if (obj["request"] is not JsonObject request)
            return;

        var resource = obj["resource"] as JsonObject;
        var resourceType = resource is null ? null : StringProperty(resource, "resourceType");
        var resourceId = resource is null ? null : StringProperty(resource, "id");
        string? scopedPath = null;
        if (!string.IsNullOrEmpty(resourceType) && !string.IsNullOrEmpty(resourceId))
        {
            scopedPath = oldPathToNewPath.TryGetValue(resourceType + "/" + resourceId, out var mapped)
                ? mapped
                : resourceType + "/" + resourceId;
        }

        if (scopedPath is not null)
            request.Remove("ifMatch");

        var url = StringProperty(request, "url");
        var ifNoneExist = StringProperty(request, "ifNoneExist");
        var conditional = !string.IsNullOrWhiteSpace(ifNoneExist) || url?.Contains('?') == true;
        if (!conditional)
        {
            var method = StringProperty(request, "method");
            if (scopedPath is not null
                && string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                request["method"] = "PUT";
                request["url"] = scopedPath;
                request.Remove("ifNoneExist");
                return;
            }

            // A PUT of this entry's own resource names that resource. An absolute
            // URL can still point at the server the bundle came from, which is not
            // the selected EHR when the entry's fullUrl is missing or a urn. Write
            // the scoped path so the import lands on the selected EHR.
            if (scopedPath is not null
                && string.Equals(method, "PUT", StringComparison.OrdinalIgnoreCase)
                && RequestNamesEntryResource(url, resourceType!, resourceId!, scopedPath))
            {
                request["url"] = scopedPath;
                return;
            }

            ReplaceStringProperty(request, "url", replacementTokens, ownedAbsolute, fhirBaseUrl);
            ReplaceStringProperty(request, "ifNoneExist", replacementTokens, ownedAbsolute, fhirBaseUrl);
            return;
        }

        if (scopedPath is null)
        {
            throw new InvalidOperationException(
                "A conditional import needs a resource id before it can be isolated to this run.");
        }

        request["method"] = "PUT";
        request["url"] = scopedPath;
        request.Remove("ifNoneExist");
    }

    /// <summary>
    /// True when a request URL is this entry's resource: <c>Type/id</c>, the scoped
    /// path, or an absolute URL on any server whose path ends in that identity.
    /// </summary>
    private static bool RequestNamesEntryResource(
        string? url,
        string resourceType,
        string resourceId,
        string scopedPath)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        var identity = Versionless(url.Trim()).TrimEnd('/');
        foreach (var candidate in new[] { resourceType + "/" + resourceId, scopedPath })
        {
            if (string.Equals(identity, candidate, StringComparison.Ordinal)
                || identity.EndsWith("/" + candidate, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void ReplaceStringProperty(
        JsonObject obj,
        string name,
        IReadOnlyDictionary<string, string> replacementTokens,
        IReadOnlyDictionary<string, string> ownedAbsolute,
        string? fhirBaseUrl)
    {
        var current = StringProperty(obj, name);
        if (current == null)
            return;

        var replaced = IsAbsoluteReference(current)
            ? ReplaceAbsolute(current, ownedAbsolute, replacementTokens, fhirBaseUrl)
            : ReplacePaths(current, replacementTokens);
        if (!string.Equals(replaced, current, StringComparison.Ordinal))
            obj[name] = replaced;
    }

    private static string ReplaceAbsolute(
        string value,
        IReadOnlyDictionary<string, string> ownedAbsolute,
        IReadOnlyDictionary<string, string> oldPathToNewPath,
        string? fhirBaseUrl)
    {
        var owned = ReplaceOwnedAbsolute(value, ownedAbsolute);
        if (!string.Equals(owned, value, StringComparison.Ordinal))
            return owned;

        return ReplaceOnSelectedServer(value, fhirBaseUrl, oldPathToNewPath) ?? value;
    }

    private static bool IsAbsoluteReference(string? value) =>
        value != null
        && (value.Contains("://", StringComparison.Ordinal) || value.StartsWith("//", StringComparison.Ordinal));

    private static string ReplaceOwnedAbsolute(string value, IReadOnlyDictionary<string, string> ownedAbsolute)
    {
        var versionless = Versionless(value);
        var key = versionless.TrimEnd('/');
        if (!ownedAbsolute.TryGetValue(key, out var rewritten))
            return value;

        return rewritten + SuffixAfterIdentity(value, versionless.Length);
    }

    /// <summary>
    /// An absolute reference to the selected server is rewritten when the bundle
    /// entry itself used a relative or urn fullUrl, so the id change is not left
    /// pointing at the original resource. Another server is left unchanged.
    /// </summary>
    private static string? ReplaceOnSelectedServer(
        string value,
        string? fhirBaseUrl,
        IReadOnlyDictionary<string, string> oldPathToNewPath)
    {
        if (string.IsNullOrWhiteSpace(fhirBaseUrl)
            || !Uri.TryCreate(fhirBaseUrl, UriKind.Absolute, out var baseUri))
        {
            return null;
        }

        var versionless = Versionless(value);
        var key = versionless.TrimEnd('/');
        if (!Uri.TryCreate(key, UriKind.Absolute, out var target)
            || !string.Equals(baseUri.Scheme, target.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(baseUri.IdnHost, target.IdnHost, StringComparison.OrdinalIgnoreCase)
            || baseUri.Port != target.Port)
        {
            return null;
        }

        var basePath = baseUri.AbsolutePath.TrimEnd('/');
        var targetPath = target.AbsolutePath.TrimEnd('/');
        if (!targetPath.StartsWith(basePath + "/", StringComparison.Ordinal))
            return null;

        var relative = targetPath[(basePath.Length + 1)..];
        var canonical = FhirResourcePath.Canonical(relative);
        if (canonical is null
            || !string.Equals(relative, canonical, StringComparison.Ordinal)
            || !oldPathToNewPath.TryGetValue(canonical, out var newPath))
        {
            return null;
        }
        if (!key.EndsWith("/" + canonical, StringComparison.Ordinal) && !key.EndsWith(canonical, StringComparison.Ordinal))
            return null;

        var identityLength = key.Length - canonical.Length;
        return key[..identityLength] + newPath + SuffixAfterIdentity(value, versionless.Length);
    }

    private static string SuffixAfterIdentity(string value, int identityLength)
    {
        if (identityLength >= value.Length)
            return string.Empty;

        var suffix = value[identityLength..];
        if (!suffix.StartsWith("/_history", StringComparison.OrdinalIgnoreCase))
            return suffix;

        var query = suffix.IndexOfAny(['?', '#']);
        return query >= 0 ? suffix[query..] : string.Empty;
    }

    private static string Versionless(string value)
    {
        var end = value.Length;
        var cut = value.IndexOfAny(['?', '#']);
        if (cut >= 0)
            end = cut;

        var history = value.IndexOf("/_history", StringComparison.OrdinalIgnoreCase);
        if (history >= 0 && history < end)
            end = history;

        return value[..end];
    }

    internal static string ReplacePaths(string value, IReadOnlyDictionary<string, string> oldPathToNewPath)
    {
        var result = value;
        foreach (var (oldPath, newPath) in oldPathToNewPath.OrderByDescending(pair => pair.Key.Length))
            result = ReplacePathToken(result, oldPath, newPath);
        return result;
    }

    private static string ReplacePathToken(string value, string oldPath, string newPath)
    {
        var builder = new StringBuilder(value.Length);
        var index = 0;
        while (index < value.Length)
        {
            var found = value.IndexOf(oldPath, index, StringComparison.Ordinal);
            if (found < 0)
            {
                builder.Append(value, index, value.Length - index);
                break;
            }

            var beforeOk = found == 0 || !IsLogicalIdChar(value[found - 1]);
            var end = found + oldPath.Length;
            var afterOk = end >= value.Length || !IsLogicalIdChar(value[end]);
            if (beforeOk && afterOk)
            {
                builder.Append(value, index, found - index);
                builder.Append(newPath);
                index = end;
                if (value.AsSpan(index).StartsWith("/_history", StringComparison.OrdinalIgnoreCase))
                {
                    index += "/_history".Length;
                    if (index < value.Length && value[index] == '/')
                    {
                        index++;
                        while (index < value.Length
                            && value[index] != '/'
                            && value[index] != '?'
                            && value[index] != '#')
                        {
                            index++;
                        }
                    }
                }
            }
            else
            {
                builder.Append(value, index, found - index + 1);
                index = found + 1;
            }
        }

        return builder.ToString();
    }

    private static string? StringProperty(JsonObject obj, string name)
    {
        if (obj[name] is JsonValue value && value.TryGetValue<string>(out var text))
            return text;
        return null;
    }

    private static bool IsLegalLogicalId(string id) =>
        id.Length is >= 1 and <= MaxLogicalIdLength && id.All(IsLogicalIdChar);

    private static bool IsLogicalIdChar(char value) =>
        char.IsAsciiLetterOrDigit(value) || value is '-' or '.';
}

/// <summary>
/// In-process record of what each ongoing run is using on an EHR. One executor
/// serves every run, so this is the shared view success cleanup consults.
/// A cleanup reservation is taken under the same lock as the safe-path decision
/// and stays until <see cref="Release"/>. A path this run could not expunge
/// because another run still claims it is remembered until the last claim releases.
/// </summary>
internal sealed class SharedEhrWorkRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Work> _runs = new();
    private readonly List<DeferredDelete> _deferred = [];

    public void Begin(Guid runId, string ehrKey, string? facilityId)
    {
        lock (_gate)
        {
            var key = ehrKey ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(facilityId)
                && FacilityIsBeingCleanedByAnother(runId, key, facilityId))
            {
                throw new InvalidOperationException(
                    $"Another run is removing facility {facilityId} on this EHR right now. Retry after that run finishes.");
            }

            var work = WorkFor(runId);
            work.EhrKey = key;
            if (!string.IsNullOrWhiteSpace(facilityId))
                work.FacilityId = facilityId;
        }
    }

    public void Claim(Guid runId, IEnumerable<string> resourcePaths)
    {
        ArgumentNullException.ThrowIfNull(resourcePaths);
        lock (_gate)
        {
            var work = WorkFor(runId);
            var pending = new List<string>();
            foreach (var path in resourcePaths)
            {
                var stored = FhirResourcePath.Canonical(path);
                if (stored == null)
                {
                    if (string.IsNullOrWhiteSpace(path))
                        continue;
                    stored = path.Trim();
                }

                if (PathIsBeingCleanedByAnother(runId, work.EhrKey, stored))
                {
                    throw new InvalidOperationException(
                        $"Another run is removing {stored} on this EHR right now. Retry after that run finishes.");
                }

                pending.Add(stored);
            }

            foreach (var path in pending)
                work.Paths.Add(path);
        }
    }

    /// <summary>
    /// Holds a loading reservation on this run's EHR while an existing-ID import
    /// fetches <c>$everything</c> and claims the discovered resource paths.
    /// Throws if another run on the same EHR is already cleaning FHIR resources.
    /// </summary>
    public IDisposable ReserveImportLoad(Guid runId)
    {
        lock (_gate)
        {
            var work = WorkFor(runId);
            if (AnyPathsBeingCleanedByAnother(runId, work.EhrKey))
            {
                throw new InvalidOperationException(
                    "Another run is removing FHIR resources on this EHR right now. Retry after that run finishes.");
            }

            work.ActiveImportLoads++;
            return new ImportLoadReservation(this, runId);
        }
    }

    private void ReleaseImportLoad(Guid runId)
    {
        lock (_gate)
        {
            if (_runs.TryGetValue(runId, out var work) && work.ActiveImportLoads > 0)
                work.ActiveImportLoads--;
        }
    }

    /// <summary>
    /// Drops this run. Returns deferred expunge paths on its EHR that no remaining
    /// run still claims, so a cancelled last claimant still deletes them.
    /// </summary>
    public IReadOnlyList<string> Release(Guid runId)
    {
        lock (_gate)
        {
            if (!_runs.TryGetValue(runId, out var self))
            {
                _runs.Remove(runId);
                return [];
            }

            var ehrKey = self.EhrKey;
            _runs.Remove(runId);
            if (AnyRunLoadingOn(ehrKey))
                return [];

            return TakeDue(ehrKey, PathsHeldOn(ehrKey));
        }
    }

    /// <summary>
    /// Remembers created paths this run did not expunge because another run still
    /// holds them. The original string is what a later delete sends to the server.
    /// </summary>
    public void DeferExpunge(Guid runId, IEnumerable<string> originalPaths)
    {
        ArgumentNullException.ThrowIfNull(originalPaths);
        lock (_gate)
        {
            if (!_runs.TryGetValue(runId, out var self))
                return;

            foreach (var path in originalPaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                var canonical = FhirResourcePath.Canonical(path) ?? path.Trim();
                if (_deferred.Exists(item =>
                        string.Equals(item.EhrKey, self.EhrKey, StringComparison.Ordinal)
                        && string.Equals(item.Canonical, canonical, StringComparison.Ordinal)))
                {
                    continue;
                }

                _deferred.Add(new DeferredDelete(self.EhrKey, path, canonical));
            }
        }
    }

    /// <summary>
    /// Paths deferred on this run's EHR that no other run still claims.
    /// This run's own claims do not keep them, so the last claimant can delete
    /// them during its own cleanup. Removed from the list so <see cref="Release"/>
    /// does not delete them again.
    /// </summary>
    public IReadOnlyList<string> TakeDeferredExpunge(Guid runId)
    {
        lock (_gate)
        {
            if (!_runs.TryGetValue(runId, out var self))
                return [];
            if (AnyOtherRunLoadingOn(runId, self.EhrKey))
                return [];

            return TakeDue(self.EhrKey, PathsHeldByOthersCore(runId));
        }
    }

    private List<string> TakeDue(string ehrKey, HashSet<string> heldByOthers)
    {
        var due = new List<string>();
        _deferred.RemoveAll(item =>
        {
            if (!string.Equals(item.EhrKey, ehrKey, StringComparison.Ordinal))
                return false;
            if (heldByOthers.Contains(item.Canonical))
                return false;

            due.Add(item.Original);
            return true;
        });
        return due;
    }

    private HashSet<string> PathsHeldOn(string ehrKey)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var work in _runs.Values)
        {
            if (!string.Equals(work.EhrKey, ehrKey, StringComparison.Ordinal))
                continue;
            held.UnionWith(work.Paths);
        }

        return held;
    }

    /// <summary>
    /// Decides what this run may remove and reserves it before the lock is released.
    /// A path or facility another run on the same EHR still holds is left unmarked.
    /// </summary>
    public CleanupReservation ReserveCleanup(
        Guid runId,
        IEnumerable<string> createdPaths,
        string? facilityId,
        bool cleaningPaths,
        bool cleaningFacility)
    {
        ArgumentNullException.ThrowIfNull(createdPaths);
        lock (_gate)
        {
            var work = WorkFor(runId);
            IReadOnlyList<string> safe = cleaningPaths && !AnyOtherRunLoadingOn(runId, work.EhrKey)
                ? ParallelRunSafety.PathsSafeToExpunge(createdPaths, PathsHeldByOthersCore(runId))
                : [];
            work.PathsBeingCleaned.Clear();
            if (cleaningPaths)
            {
                foreach (var path in safe)
                    work.PathsBeingCleaned.Add(FhirResourcePath.Canonical(path) ?? path);
            }

            var facilityHeld = ParallelRunSafety.FacilityIsHeldByAnotherRun(
                facilityId, FacilitiesHeldByOthersCore(runId));
            work.FacilityBeingCleaned = cleaningFacility
                && !facilityHeld
                && !string.IsNullOrWhiteSpace(facilityId)
                ? facilityId
                : string.Empty;
            return new CleanupReservation(safe, facilityHeld);
        }
    }

    public IReadOnlySet<string> PathsHeldByOthers(Guid runId)
    {
        lock (_gate)
            return PathsHeldByOthersCore(runId);
    }

    /// <summary>
    /// Facilities another ongoing run on this same endpoint still holds.
    /// A run on a different endpoint does not block cleanup here.
    /// </summary>
    public IReadOnlyCollection<string> FacilitiesHeldByOthers(Guid runId)
    {
        lock (_gate)
            return FacilitiesHeldByOthersCore(runId);
    }

    private HashSet<string> PathsHeldByOthersCore(Guid runId)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        if (!_runs.TryGetValue(runId, out var self))
            return held;

        foreach (var (id, work) in _runs)
        {
            if (id == runId)
                continue;
            if (!string.Equals(work.EhrKey, self.EhrKey, StringComparison.Ordinal))
                continue;
            held.UnionWith(work.Paths);
        }

        return held;
    }

    private HashSet<string> FacilitiesHeldByOthersCore(Guid runId)
    {
        var facilities = new HashSet<string>(StringComparer.Ordinal);
        if (!_runs.TryGetValue(runId, out var self))
            return facilities;

        foreach (var (id, work) in _runs)
        {
            if (id == runId || string.IsNullOrWhiteSpace(work.FacilityId))
                continue;
            if (!string.Equals(work.EhrKey, self.EhrKey, StringComparison.Ordinal))
                continue;
            facilities.Add(work.FacilityId);
        }

        return facilities;
    }

    private bool PathIsBeingCleanedByAnother(Guid runId, string ehrKey, string path)
    {
        foreach (var (id, work) in _runs)
        {
            if (id == runId || !string.Equals(work.EhrKey, ehrKey, StringComparison.Ordinal))
                continue;
            if (work.PathsBeingCleaned.Contains(path))
                return true;
        }

        return false;
    }

    private bool AnyPathsBeingCleanedByAnother(Guid runId, string ehrKey)
    {
        foreach (var (id, work) in _runs)
        {
            if (id == runId || !string.Equals(work.EhrKey, ehrKey, StringComparison.Ordinal))
                continue;
            if (work.PathsBeingCleaned.Count > 0)
                return true;
        }

        return false;
    }

    private bool AnyOtherRunLoadingOn(Guid runId, string ehrKey)
    {
        foreach (var (id, work) in _runs)
        {
            if (id == runId || !string.Equals(work.EhrKey, ehrKey, StringComparison.Ordinal))
                continue;
            if (work.ActiveImportLoads > 0)
                return true;
        }

        return false;
    }

    private bool AnyRunLoadingOn(string ehrKey)
    {
        foreach (var work in _runs.Values)
        {
            if (!string.Equals(work.EhrKey, ehrKey, StringComparison.Ordinal))
                continue;
            if (work.ActiveImportLoads > 0)
                return true;
        }

        return false;
    }

    private bool FacilityIsBeingCleanedByAnother(Guid runId, string ehrKey, string facilityId)
    {
        foreach (var (id, work) in _runs)
        {
            if (id == runId || !string.Equals(work.EhrKey, ehrKey, StringComparison.Ordinal))
                continue;
            if (string.Equals(work.FacilityBeingCleaned, facilityId, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private Work WorkFor(Guid runId)
    {
        if (!_runs.TryGetValue(runId, out var work))
        {
            work = new Work();
            _runs[runId] = work;
        }

        return work;
    }

    private sealed class Work
    {
        public string EhrKey { get; set; } = string.Empty;
        public string FacilityId { get; set; } = string.Empty;
        public string FacilityBeingCleaned { get; set; } = string.Empty;
        public int ActiveImportLoads { get; set; }
        public HashSet<string> Paths { get; } = new(StringComparer.Ordinal);
        public HashSet<string> PathsBeingCleaned { get; } = new(StringComparer.Ordinal);
    }

    private sealed class ImportLoadReservation(SharedEhrWorkRegistry owner, Guid runId) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.ReleaseImportLoad(runId);
        }
    }

    private sealed record DeferredDelete(string EhrKey, string Original, string Canonical);
}

internal readonly record struct CleanupReservation(
    IReadOnlyList<string> SafePaths,
    bool FacilityHeldByAnotherRun);

/// <summary>
/// One FHIR resource as <c>Type/id</c>. Transaction responses often return an
/// absolute location, while a run's claim is the relative path. Cleanup compares
/// these forms as the same resource.
/// </summary>
internal static class FhirResourcePath
{
    public static string? Canonical(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var value = path.Trim();
        var cut = value.IndexOfAny(['?', '#']);
        if (cut >= 0)
            value = value[..cut];

        var historyAt = value.IndexOf("/_history", StringComparison.OrdinalIgnoreCase);
        if (historyAt >= 0)
            value = value[..historyAt];

        value = value.TrimEnd('/');
        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                return null;

            value = Uri.UnescapeDataString(uri.AbsolutePath).Trim('/');
        }
        else
        {
            value = value.Trim('/');
        }

        var slash = value.LastIndexOf('/');
        if (slash <= 0 || slash == value.Length - 1)
            return null;

        var type = value[..slash];
        var typeSlash = type.LastIndexOf('/');
        if (typeSlash >= 0)
            type = type[(typeSlash + 1)..];

        var id = value[(slash + 1)..];
        if (!IsResourceType(type) || !IsLogicalId(id))
            return null;

        return type + "/" + id;
    }

    private static bool IsResourceType(string type)
    {
        if (type.Length == 0)
            return false;

        foreach (var character in type)
        {
            if (!char.IsAsciiLetter(character))
                return false;
        }

        return true;
    }

    private static bool IsLogicalId(string id)
    {
        if (id.Length is < 1 or > 64 || id is "." or "..")
            return false;

        foreach (var character in id)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '-' and not '.')
                return false;
        }

        return true;
    }
}
