using System.Text.Json.Serialization;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link.Mappers;

// Data Acquisition's FHIR List configuration (six patient lists) as it appears on the wire, and its
// mapping to/from the frontend's CensusListKey strings.
//
// Declared locally because Create/Get/UpdateFhirListConfigurationAsync all return or take the
// non-generic LinkApiResponse/object — no shared DTO exists in LinkSdk for this shape yet.
internal sealed record PatientListConfigurationWire
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("facilityId")]
    public string? FacilityId { get; init; }

    [JsonPropertyName("fhirBaseServerUrl")]
    public string? FhirBaseServerUrl { get; init; }

    [JsonPropertyName("ehrPatientLists")]
    public List<EhrPatientListWire> EHRPatientLists { get; init; } = [];
}

internal sealed record EhrPatientListWire
{
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("timeFrame")]
    public string? TimeFrame { get; init; }

    [JsonPropertyName("internalId")]
    public string? InternalId { get; init; }

    [JsonPropertyName("fhirId")]
    public string? FhirId { get; init; }

    // Only present on GET api/data/{facilityId}/fhirQueryList?includePatients=true.
    [JsonPropertyName("patients")]
    public List<EhrPatientListPatientWire>? Patients { get; init; }
}

internal sealed record EhrPatientListPatientWire
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }
}

// GET api/data-acquisition/{facilityId}/fhirQueryList/lists/{status}/{timeFrame}/patients.
internal sealed record PatientListPageWire
{
    [JsonPropertyName("records")]
    public List<EhrPatientListPatientWire> Records { get; init; } = [];

    [JsonPropertyName("metadata")]
    public PatientListPageMetadataWire? Metadata { get; init; }
}

internal sealed record PatientListPageMetadataWire
{
    [JsonPropertyName("totalCount")]
    public long TotalCount { get; init; }
}

// One entry of GET api/data-acquisition/{facilityId}/fhirQueryList/lists/summary.
internal sealed record PatientListSummaryWire
{
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("timeFrame")]
    public string? TimeFrame { get; init; }

    [JsonPropertyName("found")]
    public bool Found { get; init; }

    [JsonPropertyName("patientCount")]
    public int? PatientCount { get; init; }

    [JsonPropertyName("error")]
    public string? Error { get; init; }
}

// Outbound shape for POST/PUT api/data/fhirQueryList — both bind the same FhirListConfigurationModel
// server-side, so one payload type covers create and update.
internal sealed class PatientListConfigurationPayload
{
    public string? Id { get; init; }
    public required string FacilityId { get; init; }
    public required string FhirBaseServerUrl { get; init; }
    public List<EhrPatientListPayload> EHRPatientLists { get; init; } = [];
}

internal sealed class EhrPatientListPayload
{
    public required string Status { get; init; }
    public required string TimeFrame { get; init; }
    public required string FhirId { get; init; }
}

internal static class PatientListConfigurationMapper
{
    // (Status, TimeFrame) pairs, in the order the frontend's CensusListKey enumerates them.
    private static readonly IReadOnlyList<(string Key, string Status, string TimeFrame)> ListKeys =
    [
        (CensusListKeys.AdmitLt24, "Admit", "LessThan24Hours"),
        (CensusListKeys.Admit24To48, "Admit", "Between24To48Hours"),
        (CensusListKeys.AdmitGt48, "Admit", "MoreThan48Hours"),
        (CensusListKeys.DischargeLt24, "Discharge", "LessThan24Hours"),
        (CensusListKeys.Discharge24To48, "Discharge", "Between24To48Hours"),
        (CensusListKeys.DischargeGt48, "Discharge", "MoreThan48Hours")
    ];

    public static IReadOnlyDictionary<string, string> ToPatientListIds(PatientListConfigurationWire? source)
    {
        if (source is null)
        {
            return new Dictionary<string, string>();
        }

        var byStatusAndTimeFrame = source.EHRPatientLists.ToDictionary(
            list => (list.Status, list.TimeFrame),
            list => list.FhirId ?? string.Empty);

        var result = new Dictionary<string, string>();
        foreach (var (key, status, timeFrame) in ListKeys)
        {
            if (byStatusAndTimeFrame.TryGetValue((status, timeFrame), out var fhirId) && !string.IsNullOrWhiteSpace(fhirId))
            {
                result[key] = fhirId;
            }
        }

        return result;
    }

    // The configured list behind one of the frontend's CensusListKey strings, or null when the key
    // is unknown or that list is not configured.
    public static EhrPatientListWire? FindList(PatientListConfigurationWire? source, string listKey)
    {
        var entry = ListKeys.FirstOrDefault(candidate => candidate.Key == listKey);
        if (entry.Key is null || source is null)
        {
            return null;
        }

        return source.EHRPatientLists.FirstOrDefault(list => list.Status == entry.Status && list.TimeFrame == entry.TimeFrame);
    }

    // The Data Acquisition status and time frame names behind one of the frontend's list keys; false
    // when the key is unknown.
    public static bool TryGetStatusAndTimeFrame(string listKey, out string status, out string timeFrame)
    {
        var entry = ListKeys.FirstOrDefault(candidate => candidate.Key == listKey);
        status = entry.Status ?? string.Empty;
        timeFrame = entry.TimeFrame ?? string.Empty;
        return entry.Key is not null;
    }

    // One summary per list key, in the frontend's order. A list Data Acquisition has no entry for is
    // reported as not found rather than left out, so the caller always sees all six.
    public static IReadOnlyList<CensusListSummary> ToCensusListSummaries(IReadOnlyList<PatientListSummaryWire>? source)
    {
        return ListKeys.Select(entry =>
        {
            var match = source?.FirstOrDefault(item => item.Status == entry.Status && item.TimeFrame == entry.TimeFrame);

            return new CensusListSummary
            {
                ListKey = entry.Key,
                Found = match?.Found ?? false,
                PatientCount = match?.PatientCount,
                Error = match?.Error
            };
        }).ToList();
    }

    public static CensusPatient[] ToCensusPatients(IEnumerable<EhrPatientListPatientWire>? patients)
    {
        return patients?
            .Where(patient => !string.IsNullOrWhiteSpace(patient.Id))
            .Select(ToCensusPatient)
            .ToArray() ?? [];
    }

    public static CensusPatient ToCensusPatient(EhrPatientListPatientWire patient)
    {
        var result = new CensusPatient { Id = patient.Id!, Name = patient.Name };
        var name = patient.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return result;
        }

        string? last;
        string? first;
        if (name.Contains(NhsnAppConstants.Poi.PatientNameSeparator))
        {
            var parts = name.Split(NhsnAppConstants.Poi.PatientNameSeparator, 2, StringSplitOptions.TrimEntries);
            (last, first) = (parts[0], parts[1]);
        }
        else
        {
            var parts = name.Split(NhsnAppConstants.Poi.PatientNameWordSeparator, 2, StringSplitOptions.TrimEntries);
            (first, last) = parts.Length == 2 ? (parts[0], parts[1]) : (null, parts[0]);
        }

        result.LastName = string.IsNullOrEmpty(last) ? null : last;
        result.FirstName = string.IsNullOrEmpty(first) ? null : first;
        return result;
    }

    public static IReadOnlyList<CensusListResult> ToCensusListResults(PatientListConfigurationWire? source)
    {
        return ListKeys.Select(entry =>
        {
            var patients = ToCensusPatients(FindList(source, entry.Key));

            return new CensusListResult
            {
                ListKey = entry.Key,
                PatientCount = patients.Length,
                Patients = patients
            };
        }).ToList();
    }

    public static CensusPatient[] ToCensusPatients(EhrPatientListWire? list) => ToCensusPatients(list?.Patients);

    // Every one of the six keys must carry a non-empty id — Data Acquisition rejects anything but
    // exactly six complete entries. The caller is expected to have validated this already; this
    // throws rather than silently omitting a list Data Acquisition would then reject anyway.
    public static List<EhrPatientListPayload> ToWireLists(IReadOnlyDictionary<string, string> patientListIds)
    {
        return ListKeys.Select(entry =>
        {
            if (!patientListIds.TryGetValue(entry.Key, out var fhirId) || string.IsNullOrWhiteSpace(fhirId))
            {
                throw new InvalidOperationException($"PatientListIds is missing a value for '{entry.Key}'.");
            }

            return new EhrPatientListPayload
            {
                Status = entry.Status,
                TimeFrame = entry.TimeFrame,
                FhirId = fhirId
            };
        }).ToList();
    }
}
