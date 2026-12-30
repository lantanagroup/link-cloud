using System.Text.Json;
using LantanaGroup.Link.Report.Application.Serialization;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LegacyReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;

namespace UnitTests.LinkSdk;

/// <summary>
/// Deserializes a payload captured from the running Report service into the SDK's models.
/// </summary>
/// <remarks>
/// The SDK models are hand-written and decoupled from the service's own, so nothing at compile time ties
/// them to what the service actually serializes. A renamed or re-cased property does not fail to build --
/// it silently deserializes as null or zero, and an SDK consumer sees a patient with no indicators rather
/// than an error. This is the payload the service returned for the fixture patient whose HSLOC mapping is
/// partial.
/// </remarks>
[Trait("Category", "UnitTests")]
public class ReportEntryApiModelDeserializationTests
{
    private static readonly JsonSerializerOptions Options =
        new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public void PatientLifecycleAndLegacyStatusesSurviveTheServiceResponse()
    {
        var serviceOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        serviceOptions.Converters.Add(new JsonNullableDateTimeConverter());
        var response = new ReportEntryDetailModel
        {
            ReportScheduleId = Guid.Parse("55555555-5555-5555-5555-555555555555"),
            AggregateReportBlobName = "report/patient-1.ndjson",
            MeasureReports =
            [
                new EntryMeasureReportModel
                {
                    ReportType = "ACH",
                    MeasureReportFileName = "report/patient-1-ACH.mr"
                }
            ],
            ReportingStatus = LegacyReportingStatus.PatientIdentified,
            PatientReportingStatus = PatientReportingStatus.Validation,
            PatientReportingStatusUpdatedOn = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc),
            ValidationPassed = false,
            ValidationMessageCount = 0,
            ValidationResultUpdatedOn = new DateTime(2026, 12, 7, 11, 0, 0, DateTimeKind.Utc)
        };

        var json = JsonSerializer.Serialize(response, serviceOptions);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("Validation", document.RootElement.GetProperty("patientReportingStatus").GetString());

        var entry = JsonSerializer.Deserialize<ReportEntryDetailApiModel>(json, Options)!;
        Assert.Equal(ReportingStatus.PatientIdentified, entry.ReportingStatus);
        Assert.Equal(response.PatientReportingStatus, entry.PatientReportingStatus);
        Assert.Equal(response.PatientReportingStatusUpdatedOn, entry.PatientReportingStatusUpdatedOn);
        Assert.Equal(response.ValidationPassed, entry.ValidationPassed);
        Assert.Equal(response.ValidationMessageCount, entry.ValidationMessageCount);
        Assert.Equal(response.ValidationResultUpdatedOn, entry.ValidationResultUpdatedOn);
        Assert.Equal(response.ReportScheduleId, entry.ReportScheduleId);
        Assert.Equal(response.AggregateReportBlobName, entry.AggregateReportBlobName);
        Assert.Equal(response.MeasureReports[0].MeasureReportFileName, Assert.Single(entry.MeasureReports).MeasureReportFileName);
    }

    [Fact]
    public void TheErrorMessageOfAFailedPatientSurvivesTheServiceResponse()
    {
        var serviceOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        serviceOptions.Converters.Add(new JsonNullableDateTimeConverter());
        var failed = new ReportEntryModel
        {
            PatientId = "patient-1",
            PatientReportingStatus = PatientReportingStatus.Failed,
            ErrorMessage = "Submission failed."
        };
        var submitted = new ReportEntryModel
        {
            PatientId = "patient-2",
            PatientReportingStatus = PatientReportingStatus.Submitted
        };

        var json = JsonSerializer.Serialize(
            new PagedConfigModel<ReportEntryModel>([failed, submitted], new PaginationMetadata(10, 1, 2)),
            serviceOptions);

        var page = JsonSerializer.Deserialize<PagedConfigModel<ReportEntryApiModel>>(json, Options)!;
        Assert.Equal(failed.ErrorMessage, page.Records.Single(r => r.PatientId == "patient-1").ErrorMessage);
        Assert.Null(page.Records.Single(r => r.PatientId == "patient-2").ErrorMessage);
    }

    private const string DetailPayload = """
        {
          "id": "6662f72c-d1fc-40f0-9414-2189b05c7c0a",
          "facilityId": "leglink-1076",
          "patientId": "mapping-patient-b",
          "reportingStatus": 2,
          "submissionStatus": 0,
          "locationOrgStatus": 2,
          "encounterMappingStatus": 2,
          "hslocMappingStatus": 3,
          "acquisitionEvaluatedAt": "2026-08-28T21:01:50.166Z",
          "normalizationEvaluatedAt": "2026-08-28T21:02:00.099Z",
          "measureReports": [],
          "acquisition": {
            "locationOrg": {
              "status": 1,
              "encounterCount": 2,
              "orgEncounterCount": 2,
              "assumedOrgEncounterCount": 0,
              "matches": [
                { "locationId": "icu-a", "locationName": "5 West Medical ICU", "locationAlias": "5 West Medical ICU", "partOfValue": "hosp-a", "isOrgLocation": true },
                { "locationId": "pharm-a", "locationName": "Inpatient Pharmacy", "locationAlias": "Inpatient Pharmacy", "partOfValue": "hosp-a", "isOrgLocation": true }
              ]
            }
          },
          "normalization": {
            "codeMaps": [
              {
                "sourceSystem": "http://hospital.example.org/locations",
                "targetSystem": "https://www.cdc.gov/nhsn/cdaportal/terminology/codesystem/hsloc.html",
                "status": 2,
                "mappedCount": 1,
                "unmappedCount": 1,
                "failureCount": 0,
                "unmappedCodes": [ "PHARMACY" ]
              }
            ],
            "passes": [
              { "correlationId": "c1", "queryType": "Initial", "codeMaps": [] },
              { "correlationId": "c1", "queryType": "Supplemental", "codeMaps": [] }
            ]
          }
        }
        """;

    [Fact]
    public void TheIndicatorsDeserializeOntoTheEntryModel()
    {
        var entry = JsonSerializer.Deserialize<ReportEntryDetailApiModel>(DetailPayload, Options)!;

        Assert.Equal("mapping-patient-b", entry.PatientId);
        Assert.Equal(MappingIndicatorStatus.Mapped, entry.LocationOrgStatus);
        Assert.Equal(MappingIndicatorStatus.Mapped, entry.EncounterMappingStatus);
        Assert.Equal(MappingIndicatorStatus.PartiallyMapped, entry.HslocMappingStatus);
        Assert.NotNull(entry.AcquisitionEvaluatedAt);
        Assert.NotNull(entry.NormalizationEvaluatedAt);
    }

    [Fact]
    public void TheAcquisitionEvidenceDeserializes()
    {
        var entry = JsonSerializer.Deserialize<ReportEntryDetailApiModel>(DetailPayload, Options)!;
        var org = entry.Acquisition!.LocationOrg;

        Assert.Equal(2, org.EncounterCount);
        Assert.Equal(2, org.OrgEncounterCount);
        Assert.Equal(0, org.AssumedOrgEncounterCount);

        var pharmacy = Assert.Single(org.Matches, m => m.LocationId == "pharm-a");
        Assert.Equal("hosp-a", pharmacy.PartOfValue);
        Assert.True(pharmacy.IsOrgLocation);
    }

    [Fact]
    public void TheUnmappedCodesReachTheConsumer()
    {
        var entry = JsonSerializer.Deserialize<ReportEntryDetailApiModel>(DetailPayload, Options)!;

        // The payoff of the whole feature: the code an operator would go and add to the facility's map.
        var codeMap = Assert.Single(entry.Normalization!.CodeMaps);
        Assert.Equal(1, codeMap.MappedCount);
        Assert.Equal(1, codeMap.UnmappedCount);
        Assert.Equal("PHARMACY", Assert.Single(codeMap.UnmappedCodes));
    }

    [Fact]
    public void EachAcquisitionPassIsRetained()
    {
        var entry = JsonSerializer.Deserialize<ReportEntryDetailApiModel>(DetailPayload, Options)!;

        Assert.Equal(
            ["Initial", "Supplemental"],
            entry.Normalization!.Passes.Select(p => p.QueryType));
    }

    [Fact]
    public void ASourceThatNeverReportedDeserializesAsAbsent()
    {
        const string payload = """
            {
              "patientId": "mapping-patient-c",
              "locationOrgStatus": 4,
              "hslocMappingStatus": 8,
              "acquisitionEvaluatedAt": "2026-08-28T21:01:50.166Z",
              "normalizationEvaluatedAt": null,
              "acquisition": { "locationOrg": { "encounterCount": 1, "orgEncounterCount": 0, "matches": [] } },
              "normalization": null
            }
            """;

        var entry = JsonSerializer.Deserialize<ReportEntryDetailApiModel>(payload, Options)!;

        // Absent, not an empty object -- the distinction the two timestamps exist to carry, and it has to
        // survive into the SDK or a consumer cannot tell "reported nothing" from "never reported".
        Assert.Null(entry.Normalization);
        Assert.Null(entry.NormalizationEvaluatedAt);
        Assert.NotNull(entry.Acquisition);
        Assert.Equal(MappingIndicatorStatus.Excluded, entry.HslocMappingStatus);
    }

    [Fact]
    public void ThePagedSearchResponseDeserializes()
    {
        const string payload = """
            {
              "records": [
                { "patientId": "mapping-patient-a", "locationOrgStatus": 2, "encounterMappingStatus": 2, "hslocMappingStatus": 2 },
                { "patientId": "mapping-patient-d", "locationOrgStatus": 6, "encounterMappingStatus": 4, "hslocMappingStatus": 7 }
              ],
              "metadata": { "pageSize": 10, "pageNumber": 1, "totalCount": 2, "totalPages": 1 }
            }
            """;

        var page = JsonSerializer.Deserialize<PagedConfigModel<ReportEntryApiModel>>(payload, Options)!;

        Assert.Equal(2, page.Records.Count);
        Assert.Equal(MappingIndicatorStatus.Assumed, page.Records[1].LocationOrgStatus);
        Assert.Equal(MappingIndicatorStatus.NothingToEvaluate, page.Records[1].HslocMappingStatus);

        // The grid carries no evidence; that is the per-patient operation's job.
        Assert.IsNotType<ReportEntryDetailApiModel>(page.Records[0]);
    }
}
