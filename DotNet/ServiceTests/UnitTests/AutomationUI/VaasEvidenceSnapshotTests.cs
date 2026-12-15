using System.Text.Json;
using Automation.UI.Models;
using FluentAssertions;
using LantanaGroup.Link.Automation.Link.Validation;
using LantanaGroup.Link.Shared.Application.Models.Integration.Validation;

namespace UnitTests.AutomationUI;

[Trait("Category", "UnitTests")]
public class VaasEvidenceSnapshotTests
{
    [Fact]
    public void SuccessfulEvidence_SurvivesJsonRoundTrip()
    {
        var verifiedAt = DateTimeOffset.UtcNow;
        var requestId = Guid.NewGuid();

        var snapshot = new VaasEvidenceSnapshot
        {
            FacilityId = "facility-1",
            ReportId = "report-1",
            Configuration = new VaasValidator.RubricConfiguration(
                "test-rubric",
                42,
                "1.2.0",
                "rubric-primary",
                verifiedAt),
            Outcome = "Passed",
            CompletedAt = verifiedAt.AddMinutes(1),
            ExpectedPatientOutcomes = new Dictionary<string, bool>
            {
                ["patient-1"] = true,
                ["patient-2"] = false
            },
            Results =
            [
                new RubricResultSummaryApiModel
                {
                    ResultId = 1,
                    RequestId = requestId,
                    RubricId = "test-rubric",
                    RubricVersionId = 42,
                    Status = "ACCEPTABLE",
                    HasExecutionErrors = false,
                    Subject = new RubricSubjectApiModel
                    {
                        FacilityId = "facility-1",
                        ReportId = "report-1",
                        PatientId = "patient-1"
                    },
                    Trace = new RubricTraceApiModel
                    {
                        RequestedAt = verifiedAt.AddSeconds(1),
                        CompletedAt = verifiedAt.AddSeconds(2),
                        DurationMs = 1000
                    }
                },
                new RubricResultSummaryApiModel
                {
                    ResultId = 2,
                    RequestId = Guid.NewGuid(),
                    RubricId = "test-rubric",
                    RubricVersionId = 42,
                    Status = "UNACCEPTABLE",
                    HasExecutionErrors = false,
                    Subject = new RubricSubjectApiModel
                    {
                        FacilityId = "facility-1",
                        ReportId = "report-1",
                        PatientId = "patient-2"
                    }
                }
            ]
        };

        var json = JsonSerializer.Serialize(snapshot);

        var restored =
            JsonSerializer.Deserialize<VaasEvidenceSnapshot>(json);

        restored.Should().NotBeNull();
        restored.Should().BeEquivalentTo(snapshot);
    }

    [Fact]
    public void FailedEvidence_PreservesErrorAndResults()
    {
        var snapshot = new VaasEvidenceSnapshot
        {
            FacilityId = "facility-1",
            ReportId = "report-1",
            Outcome = "Failed",
            Error = "Rubric execution errors were detected.",
            CompletedAt = DateTimeOffset.UtcNow,
            ExpectedPatientOutcomes = new Dictionary<string, bool>
            {
                ["patient-1"] = true
            },
            Results =
            [
                new RubricResultSummaryApiModel
                {
                    ResultId = 1,
                    HasExecutionErrors = true,
                    Status = "UNACCEPTABLE"
                }
            ]
        };

        var json = JsonSerializer.Serialize(snapshot);

        var restored =
            JsonSerializer.Deserialize<VaasEvidenceSnapshot>(json);

        restored.Should().NotBeNull();
        restored.Should().BeEquivalentTo(snapshot);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedEvidence_DistinguishesMissingAndEmptyResults(
        bool retrievalCompleted)
    {
        var snapshot = new VaasEvidenceSnapshot
        {
            Outcome = "Failed",
            Error = "Rubric evidence unavailable.",
            Results = retrievalCompleted
                ? new List<RubricResultSummaryApiModel>()
                : null
        };

        var json = JsonSerializer.Serialize(snapshot);

        var restored =
            JsonSerializer.Deserialize<VaasEvidenceSnapshot>(json);

        restored.Should().NotBeNull();

        if (retrievalCompleted)
        {
            restored!.Results.Should().NotBeNull();
            restored.Results.Should().BeEmpty();
        }
        else
        {
            restored!.Results.Should().BeNull();
        }
    }
}