using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

// One test per visit in the design's "A task's life, save by save" and per row of "The rules in one
// table", driven through Plan then Apply exactly as the save handler does.
[Trait("Category", "UnitTests")]
public class OnboardingTaskSaveTests
{
    private const string H1 = "H1";
    private const string H2 = "H2";
    private const string H3 = "H3";
    private const string User = "user-1";
    private const string Draft = "{\"fhirServerBaseUrl\":\"https://fhir.example.org/r4\"}";
    private const string Workflow = "{}";
    private static readonly DateTime Now = new(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Visit1_FirstSaveIncomplete_StoresDraft_DoesNotCallLink()
    {
        var row = TaskRows.InProgress(OnboardingTaskKey.Server, dataHash: null, draftJson: null);
        var rows = new List<OnboardingTask> { TaskRows.Complete(OnboardingTaskKey.Facility), row };

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: false, H1, mrnSamplesFromCensus: true);
        OnboardingTaskSave.Apply(plan, row, rows, Draft, Workflow, User, Now);

        plan.WriteToLink.Should().BeFalse();
        plan.ResetTasks.Should().BeEmpty();
        row.Status.Should().Be(OnboardingTaskStatus.InProgress);
        row.DraftJson.Should().Be(Draft);
        row.DataHash.Should().Be(H1);
        row.UpdatedBy.Should().Be(User);
        row.UpdatedOn.Should().Be(Now);
        row.SchemaVersion.Should().Be(OnboardingTaskSave.CurrentSchemaVersion);
    }

    [Fact]
    public void Visit3_InProgressFoundComplete_WritesLink_ClearsDraft_ResetsNothing()
    {
        var row = TaskRows.InProgress(OnboardingTaskKey.Server, dataHash: H2, draftJson: Draft);
        var rows = AllCompleteExcept(row);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: true, H2, mrnSamplesFromCensus: true);
        OnboardingTaskSave.Apply(plan, row, rows, Draft, Workflow, User, Now);

        plan.WriteToLink.Should().BeTrue();
        plan.ResetTasks.Should().BeEmpty();
        row.Status.Should().Be(OnboardingTaskStatus.Complete);
        row.DraftJson.Should().BeNull();
        row.DataHash.Should().Be(H2);
    }

    [Fact]
    public void CompleteWithSameValues_IsANoOpForLinkAndDependents()
    {
        var row = TaskRows.Complete(OnboardingTaskKey.Server, H2);
        var rows = AllCompleteExcept(row);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: true, H2, mrnSamplesFromCensus: true);

        plan.WriteToLink.Should().BeFalse();
        plan.ResetTasks.Should().BeEmpty();
    }

    [Fact]
    public void Visit5_CompleteEditedToIncomplete_ResetsCompleteDependents_LeavesLinkAlone()
    {
        var row = TaskRows.Complete(OnboardingTaskKey.Server, H2);
        var rows = AllCompleteExcept(row);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: false, H3, mrnSamplesFromCensus: true);
        OnboardingTaskSave.Apply(plan, row, rows, Draft, Workflow, User, Now);

        plan.WriteToLink.Should().BeFalse();
        plan.ResetTasks.Should().BeEquivalentTo([OnboardingTaskKey.Poi, OnboardingTaskKey.Mrn, OnboardingTaskKey.Test, OnboardingTaskKey.Status]);
        row.Status.Should().Be(OnboardingTaskStatus.InProgress);
        row.DraftJson.Should().Be(Draft);
        row.DataHash.Should().Be(H3);

        foreach (var key in plan.ResetTasks)
        {
            var dependent = rows.Single(r => r.TaskKey == key);
            dependent.Status.Should().Be(OnboardingTaskStatus.InProgress);
            dependent.RecheckReason.Should().Be(OnboardingTaskKey.Server);
            dependent.UpdatedOn.Should().Be(Now);
        }

        rows.Single(r => r.TaskKey == OnboardingTaskKey.Hsloc).Status.Should().Be(OnboardingTaskStatus.Complete);
    }

    [Fact]
    public void CompleteEditedStillComplete_WritesLinkAgain_AndResetsDependents()
    {
        var row = TaskRows.Complete(OnboardingTaskKey.Hsloc, H2);
        var rows = AllCompleteExcept(row);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: true, H3, mrnSamplesFromCensus: true);

        plan.WriteToLink.Should().BeTrue();
        plan.ResetTasks.Should().BeEquivalentTo([OnboardingTaskKey.Test, OnboardingTaskKey.Status]);
    }

    [Fact]
    public void Visit6b_ValueRestored_WritesLinkBecauseADraftExists_ResetsNothingMore()
    {
        // After visit 5 the row is In Progress with a draft; putting the old value back hashes to H2.
        var row = TaskRows.InProgress(OnboardingTaskKey.Server, dataHash: H3, draftJson: Draft);
        var rows = AllCompleteExcept(row);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: true, H2, mrnSamplesFromCensus: true);

        plan.WriteToLink.Should().BeTrue();
        plan.ResetTasks.Should().BeEmpty();
    }

    [Fact]
    public void Visit7_RecheckConfirmedWithUnchangedValues_SkipsLink_ClearsReason()
    {
        var row = TaskRows.InProgress(OnboardingTaskKey.Poi, dataHash: H1, draftJson: null, recheckReason: OnboardingTaskKey.Server);
        var rows = AllCompleteExcept(row);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: true, H1, mrnSamplesFromCensus: true);
        OnboardingTaskSave.Apply(plan, row, rows, "{}", Workflow, User, Now);

        plan.WriteToLink.Should().BeFalse();
        plan.ResetTasks.Should().BeEmpty();
        row.Status.Should().Be(OnboardingTaskStatus.Complete);
        row.RecheckReason.Should().BeNull();
    }

    [Fact]
    public void RecheckSavedIncomplete_KeepsReason()
    {
        var row = TaskRows.InProgress(OnboardingTaskKey.Poi, dataHash: H1, draftJson: null, recheckReason: OnboardingTaskKey.Server);
        var rows = AllCompleteExcept(row);

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: false, H2, mrnSamplesFromCensus: true);
        OnboardingTaskSave.Apply(plan, row, rows, "{}", Workflow, User, Now);

        row.RecheckReason.Should().Be(OnboardingTaskKey.Server);
        plan.ResetTasks.Should().BeEmpty();
    }

    // A retry sends the same values: the first attempt that landed moved the row to In Progress, so
    // the second finds nothing Complete to reset.
    [Fact]
    public void RetryOfAnAppliedSave_ResetsNothingTwice()
    {
        var row = TaskRows.Complete(OnboardingTaskKey.Server, H2);
        var rows = AllCompleteExcept(row);
        var first = OnboardingTaskSave.Plan(row, rows, isComplete: false, H3, mrnSamplesFromCensus: true);
        OnboardingTaskSave.Apply(first, row, rows, Draft, Workflow, User, Now);

        var retry = OnboardingTaskSave.Plan(row, rows, isComplete: false, H3, mrnSamplesFromCensus: true);

        retry.ResetTasks.Should().BeEmpty();
        retry.WriteToLink.Should().BeFalse();
    }

    [Fact]
    public void ResetOfPoi_ClearsItsEvidence()
    {
        var row = TaskRows.Complete(OnboardingTaskKey.Server, H2);
        var rows = AllCompleteExcept(row);
        var poi = rows.Single(r => r.TaskKey == OnboardingTaskKey.Poi);
        poi.WorkflowJson = "{\"censusPull\":{\"allListsFound\":true,\"dataHash\":\"P1\",\"pulledOn\":\"2026-11-01T00:00:00Z\"}}";

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: false, H3, mrnSamplesFromCensus: false);
        OnboardingTaskSave.Apply(plan, row, rows, Draft, Workflow, User, Now);

        poi.WorkflowJson.Should().Be("{}");
        poi.DraftJson.Should().BeNull("Link still holds a reset task's values");
        rows.Single(r => r.TaskKey == OnboardingTaskKey.Mrn).Status.Should().Be(OnboardingTaskStatus.Complete,
            "MRN samples were uploaded, so the server change doesn't affect them");
    }

    [Fact]
    public void NewRowFoundComplete_WritesLink()
    {
        var row = new OnboardingTask { FacilityId = TaskRows.FacilityId, TaskKey = OnboardingTaskKey.Identity };
        var rows = new List<OnboardingTask> { TaskRows.Complete(OnboardingTaskKey.Facility), TaskRows.Complete(OnboardingTaskKey.Server), row };

        var plan = OnboardingTaskSave.Plan(row, rows, isComplete: true, H1, mrnSamplesFromCensus: true);

        plan.WriteToLink.Should().BeTrue();
        plan.ResetTasks.Should().BeEmpty();
    }

    [Fact]
    public void ComputeHash_IsStableUpperHexSha256()
    {
        var first = OnboardingTaskSave.ComputeHash("{\"a\":1}");
        var second = OnboardingTaskSave.ComputeHash("{\"a\":1}");

        first.Should().Be(second);
        first.Should().HaveLength(64).And.MatchRegex("^[0-9A-F]{64}$");
        OnboardingTaskSave.ComputeHash("{\"a\":2}").Should().NotBe(first);
    }

    [Fact]
    public void ResetForVendorChange_PutsTheTasksBackForRecheckBecauseOfFacilityDetails()
    {
        var rows = TaskRows.AllComplete();

        OnboardingTaskSave.ResetForVendorChange(rows, [OnboardingTaskKey.Poi, OnboardingTaskKey.Test], "user-1", DateTime.UtcNow);

        foreach (var row in rows)
        {
            var reset = row.TaskKey is OnboardingTaskKey.Poi or OnboardingTaskKey.Test;
            row.Status.Should().Be(reset ? OnboardingTaskStatus.InProgress : OnboardingTaskStatus.Complete);
            row.RecheckReason.Should().Be(reset ? OnboardingTaskKey.Facility : null);
        }
    }

    private static List<OnboardingTask> AllCompleteExcept(OnboardingTask row)
    {
        var rows = TaskRows.AllComplete().Where(r => r.TaskKey != row.TaskKey).ToList();
        rows.Add(row);
        return rows;
    }
}
