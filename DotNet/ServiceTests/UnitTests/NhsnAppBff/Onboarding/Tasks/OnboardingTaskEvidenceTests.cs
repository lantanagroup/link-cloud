using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class OnboardingTaskEvidenceTests
{
    private const string Hash = "H2";
    private static readonly DateTime At = new(2026, 11, 19, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(true, Hash, true)]
    [InlineData(false, Hash, false)]
    [InlineData(true, "H1", false)]
    public void Server_CountsOnlyAPassingTestForTheseValues(bool success, string testedHash, bool expected)
    {
        var workflow = new OnboardingTaskWorkflow
        {
            ConnectionTest = new ConnectionTestEvidence { Success = success, DataHash = testedHash, TestedOn = At }
        };

        OnboardingTaskEvidence.IsCurrent(OnboardingTaskKey.Server, workflow, Hash).Should().Be(expected);
    }

    [Fact]
    public void Server_WithoutATest_IsNotCurrent()
    {
        OnboardingTaskEvidence.IsCurrent(OnboardingTaskKey.Server, OnboardingTaskWorkflow.Empty, Hash).Should().BeFalse();
    }

    [Theory]
    [InlineData(true, CensusReviewAnswer.Valid, Hash, true)]
    [InlineData(false, CensusReviewAnswer.Valid, Hash, false)]
    [InlineData(true, CensusReviewAnswer.DoesNotMatch, Hash, false)]
    [InlineData(true, CensusReviewAnswer.NeedsApprover, Hash, false)]
    [InlineData(true, CensusReviewAnswer.Valid, "H1", false)]
    public void Poi_NeedsAPullThatFoundEveryListAndAValidReview(bool allFound, CensusReviewAnswer answer, string pulledHash, bool expected)
    {
        var workflow = new OnboardingTaskWorkflow
        {
            CensusPull = new CensusPullEvidence { AllListsFound = allFound, DataHash = pulledHash, PulledOn = At },
            CensusReview = new CensusReviewEvidence { Answer = answer, DataHash = pulledHash, ReviewedOn = At }
        };

        OnboardingTaskEvidence.IsCurrent(OnboardingTaskKey.Poi, workflow, Hash).Should().Be(expected);
    }

    [Theory]
    [InlineData(OnboardingTaskKey.Facility)]
    [InlineData(OnboardingTaskKey.Hsloc)]
    [InlineData(OnboardingTaskKey.Mrn)]
    public void TasksWithoutEvidence_AreAlwaysCurrent(OnboardingTaskKey task)
    {
        OnboardingTaskEvidence.IsCurrent(task, OnboardingTaskWorkflow.Empty, Hash).Should().BeTrue();
    }

    [Fact]
    public void NeedsAttention_NoCheckRun_IsFalse()
    {
        OnboardingTaskEvidence.NeedsAttention(OnboardingTaskWorkflow.Empty, Hash).Should().BeFalse();
    }

    [Theory]
    [InlineData(true, Hash, false)]
    [InlineData(false, Hash, true)]
    [InlineData(true, "H1", true)]
    public void NeedsAttention_ConnectionTest_FlagsAFailedOrOutdatedTest(bool success, string testedHash, bool expected)
    {
        var workflow = new OnboardingTaskWorkflow
        {
            ConnectionTest = new ConnectionTestEvidence { Success = success, DataHash = testedHash, TestedOn = At }
        };

        OnboardingTaskEvidence.NeedsAttention(workflow, Hash).Should().Be(expected);
    }

    [Theory]
    [InlineData(true, Hash, false)]
    [InlineData(false, Hash, true)]
    [InlineData(true, "H1", true)]
    public void NeedsAttention_CensusPull_FlagsAMissingListOrOutdatedPull(bool allFound, string pulledHash, bool expected)
    {
        var workflow = new OnboardingTaskWorkflow
        {
            CensusPull = new CensusPullEvidence { AllListsFound = allFound, DataHash = pulledHash, PulledOn = At }
        };

        OnboardingTaskEvidence.NeedsAttention(workflow, Hash).Should().Be(expected);
    }

    [Theory]
    [InlineData(CensusReviewAnswer.Valid, Hash, false)]
    [InlineData(CensusReviewAnswer.NeedsApprover, Hash, false)]
    [InlineData(CensusReviewAnswer.DoesNotMatch, Hash, true)]
    [InlineData(CensusReviewAnswer.Valid, "H1", true)]
    public void NeedsAttention_CensusReview_FlagsAMismatchOrOutdatedReview(CensusReviewAnswer answer, string reviewedHash, bool expected)
    {
        var workflow = new OnboardingTaskWorkflow
        {
            CensusPull = new CensusPullEvidence { AllListsFound = true, DataHash = Hash, PulledOn = At },
            CensusReview = new CensusReviewEvidence { Answer = answer, DataHash = reviewedHash, ReviewedOn = At }
        };

        OnboardingTaskEvidence.NeedsAttention(workflow, Hash).Should().Be(expected);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, "abc", true)]
    [InlineData("ABC", "abc", true)]
    [InlineData("ABC", "other", false)]
    [InlineData("ABC", null, false)]
    public void IsPullForUsername_NeedsTheSameUsernameHash_WhenThePullRecordedOne(string? recorded, string? sent, bool expected)
    {
        var pull = new CensusPullEvidence { AllListsFound = true, DataHash = Hash, PulledOn = At, UsernameHash = recorded };

        OnboardingTaskEvidence.IsPullForUsername(pull, sent).Should().Be(expected);
    }

    [Fact]
    public void Summarize_CarriesTheCernerFileAndPatientCounts()
    {
        var workflow = new OnboardingTaskWorkflow
        {
            CensusPull = new CensusPullEvidence { AllListsFound = true, DataHash = Hash, PulledOn = At, FileCount = 3, PatientCount = 12 }
        };

        var summary = OnboardingTaskEvidence.Summarize(workflow, Hash).CensusPull!;

        summary.FileCount.Should().Be(3);
        summary.PatientCount.Should().Be(12);
    }

    [Fact]
    public void Summarize_FlagsEvidenceForOtherValuesAsNotCurrent()
    {
        var workflow = new OnboardingTaskWorkflow
        {
            ConnectionTest = new ConnectionTestEvidence { Success = true, DataHash = "H1", TestedOn = At }
        };

        var summary = OnboardingTaskEvidence.Summarize(workflow, Hash);

        summary.ConnectionTest!.Success.Should().BeTrue();
        summary.ConnectionTest.IsCurrent.Should().BeFalse();
        summary.CensusPull.Should().BeNull();
    }

    [Fact]
    public void Summarize_CarriesAFailedTestsDetail()
    {
        const string detail = "The FHIR server at https://ehr.example.org/fhir/metadata responded with HTTP 401 (Unauthorized).";
        var workflow = new OnboardingTaskWorkflow
        {
            ConnectionTest = new ConnectionTestEvidence { Success = false, Detail = detail, DataHash = Hash, TestedOn = At }
        };

        var summary = OnboardingTaskEvidence.Summarize(workflow, Hash);

        summary.ConnectionTest!.Detail.Should().Be(detail);
    }

    [Fact]
    public void WorkflowSerializer_RoundTripsAndOmitsOtherTasksFields()
    {
        var workflow = new OnboardingTaskWorkflow
        {
            AuthAcknowledged = true,
            ConnectionTest = new ConnectionTestEvidence { Success = true, DataHash = Hash, TestedOn = At }
        };

        var json = OnboardingTaskWorkflowSerializer.Write(workflow);
        var read = OnboardingTaskWorkflowSerializer.Read(json, NullLogger.Instance, TaskRows.FacilityId, OnboardingTaskKey.Server);

        json.Should().NotContain("censusPull").And.NotContain("hasMultipleFacilities");
        read.Should().BeEquivalentTo(workflow);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{not json")]
    public void WorkflowSerializer_UnreadableJson_ReadsAsEmpty(string? json)
    {
        OnboardingTaskWorkflowSerializer.Read(json, NullLogger.Instance, TaskRows.FacilityId, OnboardingTaskKey.Server)
            .Should().BeEquivalentTo(OnboardingTaskWorkflow.Empty);
    }
}
