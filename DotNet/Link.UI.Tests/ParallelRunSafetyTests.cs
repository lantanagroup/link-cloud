using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Hl7.Fhir.Model;
using Task = System.Threading.Tasks.Task;
using Automation.UI.Models;
using Automation.UI.Services;
using FluentAssertions;
using LantanaGroup.Automation;
using LantanaGroup.Automation.Configuration;
using LantanaGroup.Automation.Generation;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Automation.Helpers;
using Link.UI.Services;
using Xunit;

namespace Link.UI.Tests;

public class ParallelRunSafetyTests
{
    private const string SharedBundle = """
        {
          "resourceType": "Bundle",
          "type": "transaction",
          "entry": [
            {
              "fullUrl": "Patient/pat-1",
              "resource": {
                "resourceType": "Patient",
                "id": "pat-1"
              },
              "request": { "method": "PUT", "url": "Patient/pat-1" }
            },
            {
              "fullUrl": "Encounter/enc-1",
              "resource": {
                "resourceType": "Encounter",
                "id": "enc-1",
                "subject": { "reference": "Patient/pat-1" },
                "location": [
                  { "location": { "reference": "Location/loc-1/_history/1" } }
                ]
              },
              "request": { "method": "PUT", "url": "Encounter/enc-1" }
            },
            {
              "fullUrl": "Location/loc-1",
              "resource": {
                "resourceType": "Location",
                "id": "loc-1",
                "partOf": { "reference": "Location/loc-10" }
              },
              "request": { "method": "PUT", "url": "Location/loc-1" }
            },
            {
              "fullUrl": "Location/loc-10",
              "resource": { "resourceType": "Location", "id": "loc-10" },
              "request": { "method": "PUT", "url": "Location/loc-10" }
            }
          ]
        }
        """;

    [Fact]
    public void Two_runs_on_the_same_ehr_get_different_facilities()
    {
        var firstRun = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var secondRun = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var noneTaken = new HashSet<string>(StringComparer.Ordinal);

        var guidFacility = RunOrganizationIdAllocator.Choose(false, firstRun, noneTaken);
        var otherGuidFacility = RunOrganizationIdAllocator.Choose(false, secondRun, noneTaken);
        guidFacility.Should().Be(firstRun.ToString());
        otherGuidFacility.Should().NotBe(guidFacility);

        var taken = RunOrganizationIdAllocator.CollectInUse(
        [
            (guidFacility, guidFacility, true)
        ]);
        var numericFacility = RunOrganizationIdAllocator.Choose(
            numericOnlyFacilityId: true,
            firstRun,
            taken,
            (_, _) => 10_000);
        var nextTaken = RunOrganizationIdAllocator.CollectInUse(
        [
            (guidFacility, guidFacility, true),
            (numericFacility, numericFacility, true)
        ]);
        var reuse = () => RunOrganizationIdAllocator.Choose(
            numericOnlyFacilityId: true,
            secondRun,
            nextTaken,
            (_, _) => 10_000);
        reuse.Should().Throw<InvalidOperationException>();

        var freeDraws = new Queue<int>([10_000, 10_001]);
        var firstNumeric = RunOrganizationIdAllocator.Choose(
            true, firstRun, new HashSet<string>(StringComparer.Ordinal), (_, _) => freeDraws.Dequeue());
        var held = RunOrganizationIdAllocator.CollectInUse([(firstNumeric, firstNumeric, true)]);
        var secondFree = RunOrganizationIdAllocator.Choose(
            true, secondRun, held, (_, _) => freeDraws.Dequeue());
        secondFree.Should().NotBe(firstNumeric);
        ParallelRunSafety.FacilityIsHeldByAnotherRun(firstNumeric, [secondFree]).Should().BeFalse();
        ParallelRunSafety.FacilityIsHeldByAnotherRun(firstNumeric, [firstNumeric]).Should().BeTrue();
    }

    [Fact]
    public void One_runs_success_cleanup_does_not_expunge_the_other_runs_imported_resources()
    {
        var first = IsolateCopy(SharedBundle, "aaaa1111");
        var second = IsolateCopy(SharedBundle, "bbbb2222");

        first.Paths.Should().NotIntersectWith(second.Paths);
        first.PatientId.Should().Be("aaaa1111-pat-1");
        second.PatientId.Should().Be("bbbb2222-pat-1");
        var root = JsonNode.Parse(first.Json)!.AsObject();
        var entries = root["entry"]!.AsArray();
        Reference(entries, "Encounter", "subject").Should().Be("Patient/aaaa1111-pat-1");
        Reference(entries, "Encounter", "location", 0, "location").Should().Be("Location/aaaa1111-loc-1");
        Reference(entries, "Location", "partOf").Should().Be("Location/aaaa1111-loc-10");
        RequestUrl(entries, "Patient").Should().Be("Patient/aaaa1111-pat-1");
        first.Json.Should().NotContain("Patient/pat-1");
        first.Json.Should().NotContain("Location/loc-1/");

        var safeForFirst = ParallelRunSafety.PathsSafeToExpunge(first.Paths, second.Paths);
        safeForFirst.Should().BeEquivalentTo(first.Paths);
        safeForFirst.Should().NotIntersectWith(second.Paths);

        var overlap = first.Paths.Append("Patient/shared").ToArray();
        var stillShared = ParallelRunSafety.PathsSafeToExpunge(overlap, ["Patient/shared"]);
        stillShared.Should().NotContain("Patient/shared");
        stillShared.Should().Contain("Patient/aaaa1111-pat-1");
    }

    [Fact]
    public void An_existing_patient_id_is_not_rewritten()
    {
        var imported = new ImportedPatientInput
        {
            Source = ImportedPatientSource.ExistingId,
            PatientId = "already-there"
        };

        var paths = ImportedResourceRunScope.Isolate(imported, "aaaa1111");

        imported.PatientId.Should().Be("already-there");
        paths.Should().Equal("Patient/already-there");
    }

    [Fact]
    public void Runs_that_share_an_eight_hex_prefix_still_get_different_imported_ids()
    {
        var first = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var second = Guid.Parse("11111111-2222-2222-2222-222222222222");
        var firstTag = ImportedResourceRunScope.RunTag(first);
        var secondTag = ImportedResourceRunScope.RunTag(second);

        firstTag.Should().Be(first.ToString("N"));
        secondTag.Should().Be(second.ToString("N"));
        firstTag.Should().NotBe(secondTag);

        var firstCopy = IsolateCopy(SharedBundle, firstTag);
        var secondCopy = IsolateCopy(SharedBundle, secondTag);
        firstCopy.Paths.Should().NotIntersectWith(secondCopy.Paths);
        firstCopy.PatientId.Should().NotBe(secondCopy.PatientId);

        // A UUID original id plus the full run id is over the 64-character FHIR limit,
        // so the scoped id is the run id plus a hash of the original.
        const string longOriginal = "11111111-1111-1111-1111-111111111111";
        var firstScoped = ImportedResourceRunScope.ScopeLogicalId(firstTag, longOriginal);
        var secondScoped = ImportedResourceRunScope.ScopeLogicalId(secondTag, longOriginal);
        firstScoped.Should().NotBe(secondScoped);
        firstScoped.Should().StartWith(firstTag + "-");
        secondScoped.Should().StartWith(secondTag + "-");
        firstScoped.Length.Should().Be(firstTag.Length + 1 + 12);
        secondScoped.Length.Should().Be(secondTag.Length + 1 + 12);
        firstScoped.Length.Should().BeLessThanOrEqualTo(ImportedResourceRunScope.MaxLogicalIdLength);
    }

    [Fact]
    public void An_absolute_reference_to_another_server_keeps_its_id()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "Patient/p1",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": { "method": "PUT", "url": "Patient/p1" }
                },
                {
                  "fullUrl": "https://ehr.example/fhir/Observation/o1",
                  "resource": {
                    "resourceType": "Observation",
                    "id": "o1",
                    "subject": { "reference": "https://other.example/fhir/Patient/p1" },
                    "basedOn": [ { "reference": "https://ehr.example/fhir/Observation/o1/_history/1" } ]
                  },
                  "request": { "method": "PUT", "url": "Observation/o1" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111");

        isolated.Json.Should().Contain("https://other.example/fhir/Patient/p1");
        isolated.Json.Should().NotContain("https://other.example/fhir/Patient/aaaa1111-p1");
        isolated.Json.Should().NotContain("_history");
        isolated.Json.Should().Contain("https://ehr.example/fhir/Observation/aaaa1111-o1");
        isolated.Json.Should().Contain("\"fullUrl\":\"https://ehr.example/fhir/Observation/aaaa1111-o1\"");
        isolated.Json.Should().Contain("Patient/aaaa1111-p1");
        isolated.Json.Should().NotContain("\"url\":\"Patient/p1\"");
    }

    [Fact]
    public void A_rewritten_reference_drops_a_history_version_above_one()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "Patient/p1",
                  "resource": {
                    "resourceType": "Patient",
                    "id": "p1",
                    "link": [ { "other": { "reference": "Patient/p1/_history/7?_format=json" } } ]
                  },
                  "request": { "method": "PUT", "url": "Patient/p1" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111");

        isolated.Json.Should().Contain("Patient/aaaa1111-p1?_format=json");
        isolated.Json.Should().NotContain("_history");
    }

    [Fact]
    public void A_urn_uuid_reference_stays_a_uuid_urn()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "urn:uuid:11111111-1111-4111-8111-111111111111",
                  "resource": { "resourceType": "Patient", "id": "11111111-1111-4111-8111-111111111111" },
                  "request": { "method": "POST", "url": "Patient" }
                },
                {
                  "fullUrl": "Observation/o1",
                  "resource": {
                    "resourceType": "Observation",
                    "id": "o1",
                    "subject": { "reference": "urn:uuid:11111111-1111-4111-8111-111111111111" },
                    "focus": [ { "reference": "Patient/11111111-1111-4111-8111-111111111111" } ]
                  },
                  "request": { "method": "PUT", "url": "Observation/o1" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111");

        isolated.Json.Should().Contain("urn:uuid:11111111-1111-4111-8111-111111111111");
        isolated.Json.Should().NotContain("urn:uuid:aaaa1111");
        isolated.Json.Should().Contain("Patient/aaaa1111-11111111-1111-4111-8111-111111111111");
    }

    [Fact]
    public void A_conditional_import_becomes_a_put_of_the_scoped_id()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "Patient/p1",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": {
                    "method": "POST",
                    "url": "Patient?identifier=http://example|1",
                    "ifNoneExist": "identifier=http://example|1"
                  }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111");

        isolated.Json.Should().Contain("\"method\":\"PUT\"");
        isolated.Json.Should().Contain("\"url\":\"Patient/aaaa1111-p1\"");
        isolated.Json.Should().NotContain("ifNoneExist");
        isolated.Json.Should().NotContain("identifier=http://example|1");
    }

    [Fact]
    public void A_post_of_a_scoped_resource_becomes_a_put()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": { "method": "POST", "url": "Patient" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111");

        isolated.Json.Should().Contain("\"method\":\"PUT\"");
        isolated.Json.Should().Contain("\"url\":\"Patient/aaaa1111-p1\"");
        isolated.Json.Should().NotContain("\"method\":\"POST\"");
    }

    [Fact]
    public void A_post_without_a_resource_id_stays_a_post()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "resource": { "resourceType": "Patient" },
                  "request": { "method": "POST", "url": "Patient" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111");

        isolated.Json.Should().Contain("\"method\": \"POST\"");
        isolated.Json.Should().Contain("\"url\": \"Patient\"");
    }

    [Fact]
    public void A_conditional_import_without_a_resource_id_is_rejected()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "Patient/p1",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": { "method": "PUT", "url": "Patient/p1" }
                },
                {
                  "resource": { "resourceType": "Observation" },
                  "request": { "method": "POST", "url": "Observation", "ifNoneExist": "identifier=http://example|1" }
                }
              ]
            }
            """;

        var act = () => IsolateCopy(bundle, "aaaa1111");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*conditional import needs a resource id*");
    }

    [Fact]
    public void An_absolute_reference_on_the_selected_server_is_rewritten()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "Patient/p1",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": { "method": "PUT", "url": "Patient/p1" }
                },
                {
                  "fullUrl": "Observation/o1",
                  "resource": {
                    "resourceType": "Observation",
                    "id": "o1",
                    "subject": { "reference": "https://ehr.example/fhir/Patient/p1/_history/4" },
                    "basedOn": [ { "reference": "https://other.example/fhir/Patient/p1" } ]
                  },
                  "request": { "method": "PUT", "url": "Observation/o1" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111", "https://ehr.example/fhir");

        isolated.Json.Should().Contain("https://ehr.example/fhir/Patient/aaaa1111-p1");
        isolated.Json.Should().NotContain("_history");
        isolated.Json.Should().Contain("https://other.example/fhir/Patient/p1");
        isolated.Json.Should().NotContain("https://other.example/fhir/Patient/aaaa1111-p1");
    }

    [Fact]
    public void The_last_claimant_expunges_a_path_the_creating_run_had_to_leave()
    {
        var registry = new SharedEhrWorkRegistry();
        var runA = Guid.NewGuid();
        var runB = Guid.NewGuid();
        registry.Begin(runA, "http://ehr.example/fhir", "10001");
        registry.Begin(runB, "http://ehr.example/fhir", "10002");
        registry.Claim(runA, ["Patient/shared"]);
        registry.Claim(runB, ["Patient/shared"]);

        var reserved = registry.ReserveCleanup(
            runA, ["Patient/shared"], "10001", cleaningPaths: true, cleaningFacility: false);
        reserved.SafePaths.Should().BeEmpty();
        registry.DeferExpunge(runA, ["Patient/shared"]);

        registry.TakeDeferredExpunge(runB).Should().BeEmpty();
        registry.Release(runA).Should().BeEmpty();
        registry.TakeDeferredExpunge(runB).Should().Equal("Patient/shared");
        registry.Release(runB).Should().BeEmpty();

        var cancelled = new SharedEhrWorkRegistry();
        var creator = Guid.NewGuid();
        var holder = Guid.NewGuid();
        cancelled.Begin(creator, "http://ehr.example/fhir", "10001");
        cancelled.Begin(holder, "http://ehr.example/fhir", "10002");
        cancelled.Claim(creator, ["Patient/shared"]);
        cancelled.Claim(holder, ["Patient/shared"]);
        cancelled.DeferExpunge(creator, ["Patient/shared"]);
        cancelled.Release(creator).Should().BeEmpty();
        cancelled.Release(holder).Should().Equal("Patient/shared");
    }

    [Fact]
    public void A_long_logical_id_stays_within_the_fhir_limit()
    {
        var original = new string('a', 64);
        var scoped = ImportedResourceRunScope.ScopeLogicalId("aaaa1111", original);

        scoped.Length.Should().BeLessThanOrEqualTo(ImportedResourceRunScope.MaxLogicalIdLength);
        scoped.Should().StartWith("aaaa1111-");
        scoped.Should().NotBe(original);
    }

    [Fact]
    public void Cleanup_keeps_a_tracked_create_another_run_on_the_same_ehr_still_claims()
    {
        var registry = new SharedEhrWorkRegistry();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        registry.Begin(first, "http://ehr.example/fhir", "10001");
        registry.Begin(second, "http://ehr.example/fhir", "10002");
        registry.Claim(first, ["Patient/run-a", "Encounter/run-a"]);
        registry.Claim(second, ["Patient/run-a", "Patient/run-b"]);

        var safe = ParallelRunSafety.PathsSafeToExpunge(
            ["Patient/run-a", "Encounter/run-a"],
            registry.PathsHeldByOthers(first));

        safe.Should().Equal("Encounter/run-a");
        registry.FacilitiesHeldByOthers(first).Should().Equal("10002");
        ParallelRunSafety.FacilityIsHeldByAnotherRun("10001", registry.FacilitiesHeldByOthers(first)).Should().BeFalse();
        ParallelRunSafety.FacilityIsHeldByAnotherRun("10002", registry.FacilitiesHeldByOthers(first)).Should().BeTrue();

        registry.Release(second);
        ParallelRunSafety.PathsSafeToExpunge(
                ["Patient/run-a", "Encounter/run-a"],
                registry.PathsHeldByOthers(first))
            .Should().BeEquivalentTo(["Patient/run-a", "Encounter/run-a"]);
    }

    [Fact]
    public void An_absolute_create_location_matches_the_relative_claim()
    {
        FhirResourcePath.Canonical("https://ehr.example/fhir/Patient/shared/_history/1")
            .Should().Be("Patient/shared");
        FhirResourcePath.Canonical("Patient/shared").Should().Be("Patient/shared");

        var registry = new SharedEhrWorkRegistry();
        var creator = Guid.NewGuid();
        var reader = Guid.NewGuid();
        registry.Begin(creator, "https://ehr.example/fhir", "10001");
        registry.Begin(reader, "https://ehr.example/fhir", "10002");
        registry.Claim(reader, ["Patient/shared"]);

        var safe = ParallelRunSafety.PathsSafeToExpunge(
            [
                "https://ehr.example/fhir/Patient/shared/_history/1",
                "https://ehr.example/fhir/Patient/only-creator/_history/1"
            ],
            registry.PathsHeldByOthers(creator));

        safe.Should().Equal("https://ehr.example/fhir/Patient/only-creator/_history/1");

        var reserved = registry.ReserveCleanup(
            creator,
            [
                "https://ehr.example/fhir/Patient/shared/_history/1",
                "https://ehr.example/fhir/Patient/only-creator/_history/1"
            ],
            "10001",
            cleaningPaths: true,
            cleaningFacility: false);
        reserved.SafePaths.Should().Equal("https://ehr.example/fhir/Patient/only-creator/_history/1");

        var claimDuringCleanup = () => registry.Claim(reader, ["Patient/only-creator"]);
        claimDuringCleanup.Should().Throw<InvalidOperationException>()
            .WithMessage("*removing Patient/only-creator*Retry after that run finishes*");
    }

    [Fact]
    public void A_cleanup_reservation_rejects_a_claim_until_the_run_releases()
    {
        var registry = new SharedEhrWorkRegistry();
        var runA = Guid.NewGuid();
        var runB = Guid.NewGuid();
        var otherEhr = Guid.NewGuid();
        registry.Begin(runA, "http://ehr.example/fhir", "10001");
        registry.Begin(runB, "http://ehr.example/fhir", "10002");
        registry.Begin(otherEhr, "http://other.example/fhir", "10003");
        registry.Claim(runA, ["Patient/run-a", "Encounter/run-a"]);
        registry.Claim(runB, ["Patient/held-by-b"]);

        var reserved = registry.ReserveCleanup(
            runA,
            ["Patient/run-a", "Encounter/run-a", "Patient/held-by-b"],
            "10001",
            cleaningPaths: true,
            cleaningFacility: false);

        reserved.SafePaths.Should().Equal("Patient/run-a", "Encounter/run-a");
        var claimReserved = () => registry.Claim(runB, ["Patient/run-a", "Patient/not-added"]);
        claimReserved.Should().Throw<InvalidOperationException>()
            .WithMessage("*removing Patient/run-a*Retry after that run finishes*");
        registry.PathsHeldByOthers(runA).Should().NotContain("Patient/not-added");
        registry.Claim(otherEhr, ["Patient/run-a"]);
        registry.Claim(runB, ["Patient/run-b"]);

        LinkAutomationStartRules.ExplainStartFailure(
                new InvalidOperationException(
                    "Another run is removing Patient/run-a on this EHR right now. Retry after that run finishes."))
            .Should().Contain("Retry after that run finishes");

        registry.Release(runA);
        registry.Claim(runB, ["Patient/run-a"]);
    }

    [Fact]
    public void A_cleanup_reservation_rejects_begin_on_that_facility_until_the_run_releases()
    {
        var registry = new SharedEhrWorkRegistry();
        var runA = Guid.NewGuid();
        var runB = Guid.NewGuid();
        registry.Begin(runA, "http://ehr.example/fhir", "10001");
        registry.Begin(runB, "http://ehr.example/fhir", "10002");

        var reserved = registry.ReserveCleanup(
            runA,
            ["Patient/run-a"],
            "10001",
            cleaningPaths: true,
            cleaningFacility: true);

        reserved.FacilityHeldByAnotherRun.Should().BeFalse();
        reserved.SafePaths.Should().Equal("Patient/run-a");
        var sameFacility = () => registry.Begin(Guid.NewGuid(), "http://ehr.example/fhir", "10001");
        sameFacility.Should().Throw<InvalidOperationException>()
            .WithMessage("*removing facility 10001*Retry after that run finishes*");
        registry.Begin(Guid.NewGuid(), "http://ehr.example/fhir", "10009");
        registry.Begin(Guid.NewGuid(), "http://other.example/fhir", "10001");

        var sharedFacility = new SharedEhrWorkRegistry();
        var holder = Guid.NewGuid();
        var cleaner = Guid.NewGuid();
        sharedFacility.Begin(holder, "http://ehr.example/fhir", "10001");
        sharedFacility.Begin(cleaner, "http://ehr.example/fhir", "10001");
        var kept = sharedFacility.ReserveCleanup(
            cleaner, ["Patient/shared"], "10001", cleaningPaths: true, cleaningFacility: true);
        kept.FacilityHeldByAnotherRun.Should().BeTrue();
        kept.SafePaths.Should().Equal("Patient/shared");
        sharedFacility.Begin(Guid.NewGuid(), "http://ehr.example/fhir", "10001");

        registry.Release(runA);
        registry.Begin(Guid.NewGuid(), "http://ehr.example/fhir", "10001");
    }

    [Fact]
    public void A_different_ehr_does_not_block_expunge_of_the_same_path()
    {
        var registry = new SharedEhrWorkRegistry();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        registry.Begin(first, "http://ehr-a.example/fhir", "10001");
        registry.Begin(second, "http://ehr-b.example/fhir", "10002");
        registry.Claim(first, ["Patient/pat-1"]);
        registry.Claim(second, ["Patient/pat-1"]);

        registry.PathsHeldByOthers(first).Should().BeEmpty();
        registry.FacilitiesHeldByOthers(first).Should().BeEmpty();
        ParallelRunSafety.FacilityIsHeldByAnotherRun("10001", registry.FacilitiesHeldByOthers(first))
            .Should().BeFalse();
    }

    [Fact]
    public void Two_named_ehr_systems_keep_separate_runs_and_the_same_endpoint_stays_protected()
    {
        var host = new AutomationConfig
        {
            FhirServerBase = "http://host.example/fhir",
            FhirServerOAuth = new OAuthConfig { ClientId = "host-client" },
            FhirServerBasicAuth = new BasicAuthConfig()
        };
        var local = System("local", "https://ehr-a.example/fhir", isDefault: true);
        var sandbox = System("sandbox", "https://ehr-b.example/fhir", isDefault: false);
        var sameServer = System("alias", "https://ehr-a.example/fhir", isDefault: false);
        var localKey = EhrEndpointIdentity.From(EhrSystemCatalog.WithEndpoints(host, local));
        var sandboxKey = EhrEndpointIdentity.From(EhrSystemCatalog.WithEndpoints(host, sandbox));
        var aliasKey = EhrEndpointIdentity.From(EhrSystemCatalog.WithEndpoints(host, sameServer));

        localKey.Should().NotBe(sandboxKey);
        localKey.Should().Be(aliasKey);
        localKey.Should().NotContain("host-client");

        var registry = new SharedEhrWorkRegistry();
        var onLocal = Guid.NewGuid();
        var onSandbox = Guid.NewGuid();
        registry.Begin(onLocal, localKey, "10001");
        registry.Begin(onSandbox, sandboxKey, "10002");
        registry.Claim(onLocal, ["Patient/pat-1"]);
        registry.Claim(onSandbox, ["Patient/pat-1"]);

        ParallelRunSafety.PathsSafeToExpunge(["Patient/pat-1"], registry.PathsHeldByOthers(onLocal))
            .Should().Equal("Patient/pat-1");
        registry.FacilitiesHeldByOthers(onLocal).Should().BeEmpty();
        ParallelRunSafety.FacilityIsHeldByAnotherRun("10001", registry.FacilitiesHeldByOthers(onLocal))
            .Should().BeFalse();

        var alsoOnLocal = Guid.NewGuid();
        registry.Begin(alsoOnLocal, aliasKey, "10003");
        registry.Claim(alsoOnLocal, ["Patient/pat-1"]);

        registry.PathsHeldByOthers(onLocal).Should().Equal("Patient/pat-1");
        registry.FacilitiesHeldByOthers(onLocal).Should().Equal("10003");
        ParallelRunSafety.FacilityIsHeldByAnotherRun("10003", registry.FacilitiesHeldByOthers(onLocal))
            .Should().BeTrue();
        ParallelRunSafety.PathsSafeToExpunge(["Patient/pat-1"], registry.PathsHeldByOthers(onSandbox))
            .Should().Equal("Patient/pat-1");
    }

    [Fact]
    public void The_loader_drops_only_the_paths_another_run_still_holds()
    {
        var loader = new FhirDataLoader("http://localhost/fhir");
        loader.TrackTransactionResponseForCleanup(
            """
            {
              "resourceType": "Bundle",
              "type": "transaction-response",
              "entry": [
                { "response": { "status": "201 Created", "location": "Patient/run-a/_history/1" } },
                { "response": { "status": "201 Created", "location": "Patient/shared/_history/1" } },
                { "response": { "status": "200 OK", "location": "Patient/pre-existing/_history/4" } }
              ]
            }
            """,
            new SilentOutput());

        var forgotten = loader.ForgetCreatedResources(["Patient/shared"]);

        forgotten.Should().Be(1);
        loader.CreatedResourcePaths.Should().Equal("Patient/run-a");
        loader.CreatedResourcePaths.Should().NotContain("Patient/pre-existing");
    }

    [Fact]
    public void A_second_metrics_run_is_blocked_and_a_normal_run_is_not()
    {
        ParallelRunSafety.BlocksMetricsStart(startingMetricsRun: true, anotherMetricsRunIsOngoing: true)
            .Should().BeTrue();
        ParallelRunSafety.BlocksMetricsStart(startingMetricsRun: true, anotherMetricsRunIsOngoing: false)
            .Should().BeFalse();
        ParallelRunSafety.BlocksMetricsStart(startingMetricsRun: false, anotherMetricsRunIsOngoing: true)
            .Should().BeFalse();

        LinkAutomationStartRules.ExplainStartFailure(
                new InvalidOperationException(ParallelRunSafety.MetricsRunBlockedMessage))
            .Should().Be(ParallelRunSafety.MetricsRunBlockedMessage);
    }

    [Fact]
    public void Ehr_identity_is_the_normalized_base_url()
    {
        var first = Key(
            "HTTP://EHR.Example/fhir/",
            new OAuthConfig { ShouldAuthenticate = true, TokenEndpoint = "http://auth/token", ClientId = "client-a", ClientSecret = "secret-one" },
            new BasicAuthConfig { ShouldAuthenticate = true, Username = "user-a", Password = "pw-a" });
        var otherCredentials = Key(
            "http://ehr.example/fhir",
            new OAuthConfig { ShouldAuthenticate = true, TokenEndpoint = "http://other/token", ClientId = "client-b", ClientSecret = "secret-two" },
            new BasicAuthConfig { ShouldAuthenticate = true, Username = "user-b", Password = "pw-b" });
        var otherUrl = Key(
            "https://ehr-b.example/fhir",
            new OAuthConfig { ShouldAuthenticate = true, TokenEndpoint = "http://auth/token", ClientId = "client-a", ClientSecret = "secret-one" },
            new BasicAuthConfig { ShouldAuthenticate = true, Username = "user-a", Password = "pw-a" });

        first.Should().Be(otherCredentials);
        otherUrl.Should().NotBe(first);
        first.Should().NotContain("client");
        first.Should().NotContain("user");
        first.Should().NotContain("secret");
        first.Should().NotContain("token");
    }

    [Fact]
    public void The_same_url_with_different_credentials_protects_the_other_run()
    {
        var registry = new SharedEhrWorkRegistry();
        var sameUrl = Key(
            "https://ehr.example/fhir/",
            new OAuthConfig { ShouldAuthenticate = true, ClientId = "client-a", ClientSecret = "secret-one" },
            new BasicAuthConfig());
        var sameUrlOtherUser = Key(
            "https://ehr.example/fhir",
            new OAuthConfig(),
            new BasicAuthConfig { ShouldAuthenticate = true, Username = "user-b", Password = "pw-b" });
        var otherUrl = Key(
            "https://other.example/fhir",
            new OAuthConfig { ShouldAuthenticate = true, ClientId = "client-a", ClientSecret = "secret-one" },
            new BasicAuthConfig());

        sameUrl.Should().Be(sameUrlOtherUser);
        otherUrl.Should().NotBe(sameUrl);

        var runA = Guid.NewGuid();
        var sameServer = Guid.NewGuid();
        var elsewhere = Guid.NewGuid();
        registry.Begin(runA, sameUrl, "10001");
        registry.Begin(sameServer, sameUrlOtherUser, "10002");
        registry.Begin(elsewhere, otherUrl, "10003");
        registry.Claim(runA, ["Patient/only-a"]);
        registry.Claim(sameServer, ["Patient/shared", "Patient/only-b"]);
        registry.Claim(elsewhere, ["Patient/shared"]);

        var reserved = registry.ReserveCleanup(
            runA,
            ["Patient/shared", "Patient/only-a"],
            "10001",
            cleaningPaths: true,
            cleaningFacility: true);

        reserved.SafePaths.Should().Equal("Patient/only-a");
        reserved.FacilityHeldByAnotherRun.Should().BeFalse();
        registry.FacilitiesHeldByOthers(runA).Should().Contain("10002");
        var claimOwned = () => registry.Claim(sameServer, ["Patient/only-a"]);
        claimOwned.Should().Throw<InvalidOperationException>()
            .WithMessage("*removing Patient/only-a*Retry after that run finishes*");
        var beginOwnedFacility = () => registry.Begin(sameServer, sameUrlOtherUser, "10001");
        beginOwnedFacility.Should().Throw<InvalidOperationException>()
            .WithMessage("*removing facility 10001*Retry after that run finishes*");
        registry.FacilitiesHeldByOthers(runA).Should().Equal("10002");
        registry.Claim(elsewhere, ["Patient/only-a"]);
        registry.Begin(Guid.NewGuid(), otherUrl, "10001");
    }

    private static string Key(string url, OAuthConfig oauth, BasicAuthConfig basic) =>
        EhrEndpointIdentity.From(new AutomationConfig
        {
            FhirServerBase = url,
            FhirServerOAuth = oauth,
            FhirServerBasicAuth = basic
        });

    [Fact]
    public void The_live_pool_uses_the_scoped_bundle_id_and_not_the_original()
    {
        var isolated = new[]
        {
            new ImportedPatientInput
            {
                Source = ImportedPatientSource.Bundle,
                PatientId = "aaaa1111-pat-1"
            },
            new ImportedPatientInput
            {
                Source = ImportedPatientSource.ExistingId,
                PatientId = "already-there"
            }
        };

        var importedIds = ParallelRunSafety.PatientIdsAfterIsolate(isolated);
        var pool = LivePatientPoolBuilder.Build(
            ["aaaa1111-pat-1", "already-there"],
            profilesAlignedToPatientIds: null,
            importedIds);

        pool.Should().ContainSingle(seed => seed.PatientId == "aaaa1111-pat-1")
            .Which.Origin.Should().Be(LivePatientOrigin.Import);
        pool.Should().ContainSingle(seed => seed.PatientId == "already-there")
            .Which.Origin.Should().Be(LivePatientOrigin.Import);
        pool.Should().NotContain(seed => seed.PatientId == "pat-1");
        pool.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_live_reference_fails_before_load_when_cleanup_already_reserved_the_patient()
    {
        var registry = new SharedEhrWorkRegistry();
        var referrer = Guid.NewGuid();
        var cleaner = Guid.NewGuid();
        const string ehr = "http://ehr.example/fhir";
        registry.Begin(referrer, ehr, "10001");
        registry.Begin(cleaner, ehr, "10002");
        registry.ReserveCleanup(
            cleaner,
            ["Patient/pat-1"],
            "10002",
            cleaningPaths: true,
            cleaningFacility: false);

        var provisioner = new LivePatientProvisioner(
            referrer,
            null!,
            null!,
            null!,
            null!,
            0,
            null,
            null,
            null,
            null,
            null!,
            scopeImportedPatient: imported =>
            {
                registry.Claim(
                    referrer,
                    ImportedResourceRunScope.Isolate(imported, ImportedResourceRunScope.RunTag(referrer)));
            });

        var act = async () => await provisioner.ReferencePatientAsync("pat-1", CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*removing Patient/pat-1*Retry after that run finishes*");
    }

    [Fact]
    public async Task A_live_reference_claims_the_patient_before_the_load_and_the_rest_after()
    {
        var registry = new SharedEhrWorkRegistry();
        var referrer = Guid.NewGuid();
        var cleaner = Guid.NewGuid();
        const string ehr = "http://ehr.example/fhir";
        registry.Begin(referrer, ehr, "10001");
        registry.Begin(cleaner, ehr, "10002");

        var loadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var imported = new ImportedPatientInput
        {
            Source = ImportedPatientSource.ExistingId,
            PatientId = "pat-1",
            AutoDetect = true
        };

        var reference = LivePatientProvisioner.ClaimBeforeAndAfterLoadAsync(
            imported,
            patient =>
            {
                registry.Claim(
                    referrer,
                    ImportedResourceRunScope.Isolate(patient, ImportedResourceRunScope.RunTag(referrer)));
            },
            async ct =>
            {
                loadEntered.TrySetResult();
                await releaseLoad.Task.WaitAsync(ct);
                imported.PreLoadedEntries =
                [
                    new Bundle.EntryComponent { Resource = new Patient { Id = "pat-1" } },
                    new Bundle.EntryComponent { Resource = new Encounter { Id = "enc-1" } }
                ];
            },
            CancellationToken.None);

        await loadEntered.Task;
        var duringLoad = registry.ReserveCleanup(
            cleaner,
            ["Patient/pat-1"],
            "10002",
            cleaningPaths: true,
            cleaningFacility: false);
        duringLoad.SafePaths.Should().BeEmpty();

        releaseLoad.TrySetResult();
        await reference;

        registry.PathsHeldByOthers(cleaner).Should().BeEquivalentTo(["Patient/pat-1", "Encounter/enc-1"]);
        var afterLoad = registry.ReserveCleanup(
            cleaner,
            ["Patient/pat-1", "Encounter/enc-1"],
            "10002",
            cleaningPaths: true,
            cleaningFacility: false);
        afterLoad.SafePaths.Should().BeEmpty();

        var source = File.ReadAllText(RepoFile("DotNet/Link.UI/Engine/Services/LivePatientProvisioner.cs"));
        var bodyStart = source.IndexOf("public async Task<LiveProvisionedPatient> ReferencePatientAsync", StringComparison.Ordinal);
        var bodyEnd = source.IndexOf("internal static async Task ClaimBeforeAndAfterLoadAsync", StringComparison.Ordinal);
        var body = source[bodyStart..bodyEnd];
        body.Should().Contain("ClaimBeforeAndAfterLoadAsync(");
        body.IndexOf("ClaimBeforeAndAfterLoadAsync(", StringComparison.Ordinal)
            .Should().BeLessThan(body.IndexOf("LoadAllAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Import_load_reservation_blocks_concurrent_cleanup_until_discovered_paths_are_claimed()
    {
        var registry = new SharedEhrWorkRegistry();
        var referrer = Guid.NewGuid();
        var cleaner = Guid.NewGuid();
        const string ehr = "http://ehr.example/fhir";
        registry.Begin(referrer, ehr, "10001");
        registry.Begin(cleaner, ehr, "10002");

        var loadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var imported = new ImportedPatientInput
        {
            Source = ImportedPatientSource.ExistingId,
            PatientId = "pat-1",
            AutoDetect = true
        };

        var reference = LivePatientProvisioner.ClaimBeforeAndAfterLoadAsync(
            imported,
            patient =>
            {
                registry.Claim(
                    referrer,
                    ImportedResourceRunScope.Isolate(patient, ImportedResourceRunScope.RunTag(referrer)));
            },
            async ct =>
            {
                loadEntered.TrySetResult();
                await releaseLoad.Task.WaitAsync(ct);
                imported.PreLoadedEntries =
                [
                    new Bundle.EntryComponent { Resource = new Patient { Id = "pat-1" } },
                    new Bundle.EntryComponent { Resource = new Encounter { Id = "enc-1" } },
                    new Bundle.EntryComponent { Resource = new Observation { Id = "obs-1" } }
                ];
            },
            CancellationToken.None,
            () => registry.ReserveImportLoad(referrer));

        await loadEntered.Task;

        // While $everything is in flight, cleanup must hold back Encounter/Observation too,
        // not just Patient/pat-1, and neither TakeDeferredExpunge nor Release may delete them yet.
        var duringLoad = registry.ReserveCleanup(
            cleaner,
            ["Patient/pat-1", "Encounter/enc-1", "Observation/obs-1", "Observation/unrelated-1"],
            "10002",
            cleaningPaths: true,
            cleaningFacility: false);
        duringLoad.SafePaths.Should().BeEmpty();
        registry.DeferExpunge(cleaner, ["Patient/pat-1", "Encounter/enc-1", "Observation/obs-1", "Observation/unrelated-1"]);
        registry.TakeDeferredExpunge(cleaner).Should().BeEmpty();
        registry.Release(cleaner).Should().BeEmpty();

        releaseLoad.TrySetResult();
        await reference;

        // After the load finishes and claims discovered paths, another cleaner still cannot
        // touch Encounter/enc-1 or Observation/obs-1, while unrelated deferred paths become due
        // once the referrer finishes.
        var nextCleaner = Guid.NewGuid();
        registry.Begin(nextCleaner, ehr, "10003");
        var afterLoad = registry.ReserveCleanup(
            nextCleaner,
            ["Encounter/enc-1", "Observation/obs-1"],
            "10003",
            cleaningPaths: true,
            cleaningFacility: false);
        afterLoad.SafePaths.Should().BeEmpty();
        registry.TakeDeferredExpunge(nextCleaner).Should().Equal("Observation/unrelated-1");
        registry.Release(nextCleaner).Should().BeEmpty();
        registry.Release(referrer).Should().BeEquivalentTo(["Patient/pat-1", "Encounter/enc-1", "Observation/obs-1"]);
    }

    [Fact]
    public void Import_load_reservation_rejects_load_while_another_run_is_cleaning_fhir_paths()
    {
        var registry = new SharedEhrWorkRegistry();
        var referrer = Guid.NewGuid();
        var cleaner = Guid.NewGuid();
        const string ehr = "http://ehr.example/fhir";
        registry.Begin(referrer, ehr, "10001");
        registry.Begin(cleaner, ehr, "10002");

        registry.ReserveCleanup(
            cleaner,
            ["Encounter/enc-1"],
            "10002",
            cleaningPaths: true,
            cleaningFacility: false);

        var act = () => registry.ReserveImportLoad(referrer);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*removing FHIR resources*Retry after that run finishes*");
    }

    [Fact]
    public void The_run_engine_uses_the_parallel_run_guards()
    {
        var executor = File.ReadAllText(RepoFile("DotNet/Link.UI/Engine/Services/RunExecutor.cs"));
        executor.Should().Contain("ImportedResourceRunScope.Isolate");
        executor.Should().Contain("_sharedEhrWork.ReserveCleanup(");
        executor.Should().Contain("_sharedEhrWork.ReserveImportLoad(state.RunId)");
        executor.Should().Contain("DeferUntilProvisioningStopsAsync");
        executor.Should().Contain("LiveProvisioningDrainResult.TimedOut");
        executor.Should().Contain("LiveProvisioningDrain.DeferredNotice");
        var successDrain = executor.IndexOf("successDrain = await DrainLiveProvisioningAsync(", StringComparison.Ordinal);
        var reserve = executor.IndexOf("_sharedEhrWork.ReserveCleanup(", StringComparison.Ordinal);
        var finishDrain = executor.IndexOf("() => DrainLiveProvisioningAsync(", StringComparison.Ordinal);
        var releaseMethod = executor.IndexOf("async Task ReleaseOwnedRunScopeAsync()", StringComparison.Ordinal);
        var release = executor.IndexOf("_sharedEhrWork.Release(state.RunId)", StringComparison.Ordinal);
        successDrain.Should().BeGreaterThan(-1);
        successDrain.Should().BeLessThan(reserve, "a finished drain still reserves cleanup before expunge");
        finishDrain.Should().BeGreaterThan(reserve);
        releaseMethod.Should().BeGreaterThan(-1);
        release.Should().BeGreaterThan(releaseMethod);
        executor.Should().Contain("await ReleaseOwnedRunScopeAsync()");
        executor.Should().Contain("ForgetCreatedResources");
        executor.Should().Contain("reservation.FacilityHeldByAnotherRun");
        executor.Should().Contain("_sharedEhrWork.Release(state.RunId)");
        executor.Should().Contain("ParallelRunSafety.PatientIdsAfterIsolate(importedPatients)");
        executor.Should().Contain("EhrEndpointIdentity.From(ConfigFor(state.Options.EhrSystemName))");

        var manager = File.ReadAllText(RepoFile("DotNet/Link.UI/Engine/Services/AutomationRunManager.cs"));
        manager.Should().Contain("ParallelRunSafety.BlocksMetricsStart");
        manager.Should().Contain("ParallelRunSafety.MetricsRunBlockedMessage");
        manager.Should().Contain("RunOrganizationIdAllocator.Choose");
    }

    [Fact]
    public void Deferred_expunge_during_success_cleanup_does_not_use_the_run_token()
    {
        var executor = File.ReadAllText(RepoFile("DotNet/Link.UI/Engine/Services/RunExecutor.cs"));
        const string marker = "var due = _sharedEhrWork.TakeDeferredExpunge(state.RunId);";
        var take = executor.IndexOf(marker, StringComparison.Ordinal);
        take.Should().BeGreaterThan(-1);
        var expunge = executor.IndexOf("await ExpungeDeferredPathsAsync(due,", take, StringComparison.Ordinal);
        expunge.Should().BeGreaterThan(take);
        var end = executor.IndexOf(");", expunge, StringComparison.Ordinal);
        executor[expunge..end].Should().Contain("CancellationToken.None");
        executor[expunge..end].Should().NotContain("cancellationToken");
    }

    [Fact]
    public void Cross_server_bundle_owned_urls_and_references_retarget_to_selected_EHR_while_external_references_stay()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "https://source.example/fhir/Patient/p1",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": { "method": "PUT", "url": "Patient/p1" }
                },
                {
                  "fullUrl": "https://source.example/fhir/Observation/o1",
                  "resource": {
                    "resourceType": "Observation",
                    "id": "o1",
                    "subject": { "reference": "https://source.example/fhir/Patient/p1/_history/2" },
                    "performer": [ { "reference": "https://source.example/fhir/Practitioner/doc-1" } ],
                    "basedOn": [ { "reference": "https://other.example/fhir/Patient/p1" } ]
                  },
                  "request": { "method": "PUT", "url": "Observation/o1" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111", "https://ehr.example/fhir/");
        var entries = JsonNode.Parse(isolated.Json)!["entry"]!.AsArray();

        entries[0]!["fullUrl"]!.GetValue<string>().Should().Be("https://ehr.example/fhir/Patient/aaaa1111-p1");
        entries[1]!["fullUrl"]!.GetValue<string>().Should().Be("https://ehr.example/fhir/Observation/aaaa1111-o1");
        Reference(entries, "Observation", "subject").Should().Be("https://ehr.example/fhir/Patient/aaaa1111-p1");
        Reference(entries, "Observation", "performer", arrayIndex: 0)
            .Should().Be("https://source.example/fhir/Practitioner/doc-1");
        Reference(entries, "Observation", "basedOn", arrayIndex: 0)
            .Should().Be("https://other.example/fhir/Patient/p1");
    }

    [Fact]
    public void Scoped_version_aware_put_and_conditional_put_clear_ifMatch()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "Patient/p1",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": {
                    "method": "PUT",
                    "url": "Patient/p1",
                    "ifMatch": "W/\"7\""
                  }
                },
                {
                  "fullUrl": "Observation/o1",
                  "resource": { "resourceType": "Observation", "id": "o1" },
                  "request": {
                    "method": "PUT",
                    "url": "Observation?identifier=o1",
                    "ifMatch": "W/\"3\""
                  }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111", "https://ehr.example/fhir");
        var entries = JsonNode.Parse(isolated.Json)!["entry"]!.AsArray();

        var patientRequest = entries[0]!["request"]!.AsObject();
        patientRequest["method"]!.GetValue<string>().Should().Be("PUT");
        patientRequest["url"]!.GetValue<string>().Should().Be("Patient/aaaa1111-p1");
        patientRequest.ContainsKey("ifMatch").Should().BeFalse();

        var observationRequest = entries[1]!["request"]!.AsObject();
        observationRequest["method"]!.GetValue<string>().Should().Be("PUT");
        observationRequest["url"]!.GetValue<string>().Should().Be("Observation/aaaa1111-o1");
        observationRequest.ContainsKey("ifMatch").Should().BeFalse();
    }

    [Fact]
    public void An_absolute_put_url_on_the_source_server_is_written_as_the_scoped_path()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "urn:uuid:11111111-1111-1111-1111-111111111111",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": { "method": "PUT", "url": "https://source.example/fhir/Patient/p1" }
                },
                {
                  "resource": { "resourceType": "Observation", "id": "o1" },
                  "request": { "method": "PUT", "url": "https://source.example/fhir/Observation/o1" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111", "https://selected.example/fhir");
        var entries = JsonNode.Parse(isolated.Json)!["entry"]!.AsArray();

        entries[0]!["request"]!["url"]!.GetValue<string>().Should().Be("Patient/aaaa1111-p1");
        entries[1]!["request"]!["url"]!.GetValue<string>().Should().Be("Observation/aaaa1111-o1");
    }

    [Fact]
    public void Same_host_nested_fhir_base_reference_is_not_rewritten()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "type": "transaction",
              "entry": [
                {
                  "fullUrl": "Patient/p1",
                  "resource": { "resourceType": "Patient", "id": "p1" },
                  "request": { "method": "PUT", "url": "Patient/p1" }
                },
                {
                  "fullUrl": "Observation/o1",
                  "resource": {
                    "resourceType": "Observation",
                    "id": "o1",
                    "subject": { "reference": "https://ehr.example/fhir/Patient/p1" },
                    "basedOn": [ { "reference": "https://ehr.example/fhir/other/Patient/p1" } ]
                  },
                  "request": { "method": "PUT", "url": "Observation/o1" }
                }
              ]
            }
            """;

        var isolated = IsolateCopy(bundle, "aaaa1111", "https://ehr.example/fhir");
        var entries = JsonNode.Parse(isolated.Json)!["entry"]!.AsArray();

        Reference(entries, "Observation", "subject").Should().Be("https://ehr.example/fhir/Patient/aaaa1111-p1");
        Reference(entries, "Observation", "basedOn", arrayIndex: 0)
            .Should().Be("https://ehr.example/fhir/other/Patient/p1");
    }

    [Fact]
    public async Task DeleteResourcesWithExpungeAsync_deduplicates_paths_case_sensitively()
    {
        var requests = new ConcurrentBag<string>();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var acceptTask = Task.Run(async () =>
        {
            while (!serverCts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(serverCts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }

                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true))
                {
                    var requestLine = await reader.ReadLineAsync(serverCts.Token);
                    if (!string.IsNullOrEmpty(requestLine))
                        requests.Add(requestLine);

                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync(serverCts.Token)))
                    {
                    }

                    var response = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(response, serverCts.Token);
                }
            }
        });

        try
        {
            var loader = new FhirDataLoader($"http://127.0.0.1:{port}/fhir");
            var result = await loader.DeleteResourcesWithExpungeAsync(
                ["Observation/Foo", "Observation/foo", "Observation/Foo"],
                serverCts.Token);

            result.Succeeded.Should().Be(2);
            result.Failed.Should().Be(0);
            requests.Should().BeEquivalentTo(
                [
                    "DELETE /fhir/Observation/Foo?_expunge=true HTTP/1.1",
                    "DELETE /fhir/Observation/foo?_expunge=true HTTP/1.1"
                ]);
        }
        finally
        {
            await serverCts.CancelAsync();
            listener.Stop();
            await acceptTask;
        }
    }

    private static string Reference(JsonArray entries, string resourceType, string property, int? arrayIndex = null, string? nested = null)
    {
        var resource = Resource(entries, resourceType);
        JsonNode? node = resource[property];
        if (arrayIndex.HasValue)
            node = node!.AsArray()[arrayIndex.Value];
        if (nested != null)
            node = node![nested];
        if (node is JsonObject obj)
            return obj["reference"]!.GetValue<string>();
        return node!.GetValue<string>();
    }

    private static string RequestUrl(JsonArray entries, string resourceType)
    {
        foreach (var entry in entries)
        {
            if (entry?["resource"]?["resourceType"]?.GetValue<string>() != resourceType)
                continue;
            return entry!["request"]!["url"]!.GetValue<string>();
        }

        throw new InvalidOperationException(resourceType);
    }

    private static JsonObject Resource(JsonArray entries, string resourceType)
    {
        foreach (var entry in entries)
        {
            if (entry?["resource"]?["resourceType"]?.GetValue<string>() == resourceType)
                return entry["resource"]!.AsObject();
        }

        throw new InvalidOperationException(resourceType);
    }

    private static (string PatientId, string Json, IReadOnlyList<string> Paths) IsolateCopy(
        string bundle,
        string runTag,
        string? fhirBaseUrl = null)
    {
        var imported = new ImportedPatientInput
        {
            Source = ImportedPatientSource.Bundle,
            PatientId = "pat-1",
            BundleJson = bundle
        };
        var paths = ImportedResourceRunScope.Isolate(imported, runTag, fhirBaseUrl);
        return (imported.PatientId, imported.BundleJson!, paths);
    }

    private static NamedEhrSystem System(string name, string url, bool isDefault) =>
        new(name, url, url, null, isDefault, new OAuthConfig(), new BasicAuthConfig());

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DotNet", "Link.UI", "Link.UI.csproj")))
            dir = dir.Parent;
        dir.Should().NotBeNull();
        return Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private sealed class SilentOutput : IAutomationOutput
    {
        public void WriteLine(string message) { }
        public void WriteLine(string format, params object[] args) { }
    }
}
