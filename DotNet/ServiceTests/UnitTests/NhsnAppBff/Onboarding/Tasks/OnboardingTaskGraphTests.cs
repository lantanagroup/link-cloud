using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class OnboardingTaskGraphTests
{
    private static readonly OnboardingTaskKey[] StepTwo =
    [
        OnboardingTaskKey.Hsloc, OnboardingTaskKey.Encounter, OnboardingTaskKey.Poi, OnboardingTaskKey.Identity, OnboardingTaskKey.Mrn
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IsAvailable_Facility_FollowsVendorSelection(bool vendorSelected)
    {
        OnboardingTaskGraph.IsAvailable(OnboardingTaskKey.Facility, new HashSet<OnboardingTaskKey>(), vendorSelected)
            .Should().Be(vendorSelected);
    }

    [Fact]
    public void IsAvailable_Server_RequiresFacilityComplete()
    {
        OnboardingTaskGraph.IsAvailable(OnboardingTaskKey.Server, new HashSet<OnboardingTaskKey>(), true).Should().BeFalse();
        OnboardingTaskGraph.IsAvailable(OnboardingTaskKey.Server, new HashSet<OnboardingTaskKey> { OnboardingTaskKey.Facility }, true)
            .Should().BeTrue();
    }

    [Theory]
    [InlineData(OnboardingTaskKey.Hsloc)]
    [InlineData(OnboardingTaskKey.Encounter)]
    [InlineData(OnboardingTaskKey.Poi)]
    [InlineData(OnboardingTaskKey.Identity)]
    [InlineData(OnboardingTaskKey.Mrn)]
    public void IsAvailable_StepTwoTask_RequiresFacilityAndServerOnly(OnboardingTaskKey task)
    {
        OnboardingTaskGraph.IsAvailable(task, new HashSet<OnboardingTaskKey> { OnboardingTaskKey.Facility }, true).Should().BeFalse();
        OnboardingTaskGraph.IsAvailable(task, new HashSet<OnboardingTaskKey> { OnboardingTaskKey.Facility, OnboardingTaskKey.Server }, true)
            .Should().BeTrue();
    }

    [Fact]
    public void IsAvailable_Test_RequiresEveryStepTwoTask()
    {
        var complete = new HashSet<OnboardingTaskKey>(StepTwo.SkipLast(1)) { OnboardingTaskKey.Facility, OnboardingTaskKey.Server };

        OnboardingTaskGraph.IsAvailable(OnboardingTaskKey.Test, complete, true).Should().BeFalse();

        complete.Add(OnboardingTaskKey.Mrn);
        OnboardingTaskGraph.IsAvailable(OnboardingTaskKey.Test, complete, true).Should().BeTrue();
    }

    [Theory]
    [InlineData(OnboardingTaskKey.Test, false)]
    [InlineData(OnboardingTaskKey.Status, false)]
    [InlineData(OnboardingTaskKey.Server, true)]
    [InlineData(OnboardingTaskKey.Mrn, true)]
    public void IsAutoSaved_OnlyTestAndStatusCompleteByAction(OnboardingTaskKey task, bool expected)
    {
        OnboardingTaskGraph.IsAutoSaved(task).Should().Be(expected);
    }

    [Fact]
    public void TasksToReset_Server_ReturnsItsCompleteDependents()
    {
        var complete = new HashSet<OnboardingTaskKey>(Enum.GetValues<OnboardingTaskKey>());

        OnboardingTaskGraph.TasksToReset(OnboardingTaskKey.Server, complete, mrnSamplesFromCensus: true)
            .Should().BeEquivalentTo([OnboardingTaskKey.Poi, OnboardingTaskKey.Mrn, OnboardingTaskKey.Test, OnboardingTaskKey.Status]);
    }

    [Fact]
    public void TasksToReset_LeavesUnfinishedDependentsAlone()
    {
        var complete = new HashSet<OnboardingTaskKey> { OnboardingTaskKey.Facility, OnboardingTaskKey.Server, OnboardingTaskKey.Poi };

        OnboardingTaskGraph.TasksToReset(OnboardingTaskKey.Server, complete, mrnSamplesFromCensus: true)
            .Should().Equal(OnboardingTaskKey.Poi);
    }

    [Fact]
    public void TasksToResetForVendorChange_ReturnsTheCompleteVendorDependents()
    {
        var complete = new HashSet<OnboardingTaskKey>(Enum.GetValues<OnboardingTaskKey>());

        OnboardingTaskGraph.TasksToResetForVendorChange(complete, mrnSamplesFromCensus: true)
            .Should().BeEquivalentTo([OnboardingTaskKey.Poi, OnboardingTaskKey.Mrn, OnboardingTaskKey.Test, OnboardingTaskKey.Status]);
    }

    [Fact]
    public void TasksToResetForVendorChange_LeavesUnfinishedTasksAndUploadedMrnAlone()
    {
        var complete = new HashSet<OnboardingTaskKey> { OnboardingTaskKey.Facility, OnboardingTaskKey.Server, OnboardingTaskKey.Mrn };

        OnboardingTaskGraph.TasksToResetForVendorChange(complete, mrnSamplesFromCensus: false).Should().BeEmpty();
    }

    [Fact]
    public void TasksToReset_SkipsMrn_WhenItsSamplesWereUploaded()
    {
        var complete = new HashSet<OnboardingTaskKey>(Enum.GetValues<OnboardingTaskKey>());

        OnboardingTaskGraph.TasksToReset(OnboardingTaskKey.Poi, complete, mrnSamplesFromCensus: false)
            .Should().BeEquivalentTo([OnboardingTaskKey.Test, OnboardingTaskKey.Status]);
    }

    [Theory]
    [InlineData(OnboardingTaskKey.Test)]
    [InlineData(OnboardingTaskKey.Status)]
    public void TasksToReset_ActionTasks_ResetNothing(OnboardingTaskKey task)
    {
        var complete = new HashSet<OnboardingTaskKey>(Enum.GetValues<OnboardingTaskKey>());

        OnboardingTaskGraph.TasksToReset(task, complete, mrnSamplesFromCensus: true).Should().BeEmpty();
    }

    [Theory]
    [InlineData(OnboardingTaskKey.Server, true)]
    [InlineData(OnboardingTaskKey.Poi, true)]
    [InlineData(OnboardingTaskKey.Hsloc, false)]
    public void CanReset_Mrn_OnlyFromServerAndPoi(OnboardingTaskKey changed, bool expected)
    {
        OnboardingTaskGraph.CanReset(changed, OnboardingTaskKey.Mrn).Should().Be(expected);
    }

    [Fact]
    public void DeriveStatus_NoRowsAndNoVendor_EverythingNotAvailable()
    {
        var states = OnboardingTaskGraph.DeriveStatus([], vendorSelected: false);

        states.Should().HaveCount(Enum.GetValues<OnboardingTaskKey>().Length);
        states.Should().OnlyContain(state => state.Status == TaskDisplayStatus.NotAvailable);
    }

    [Fact]
    public void DeriveStatus_AvailableTaskWithoutRow_IsReady()
    {
        var states = OnboardingTaskGraph.DeriveStatus([TaskRows.Complete(OnboardingTaskKey.Facility)], vendorSelected: true);

        states.Single(s => s.Key == OnboardingTaskKey.Server).Status.Should().Be(TaskDisplayStatus.Ready);
        states.Single(s => s.Key == OnboardingTaskKey.Hsloc).Status.Should().Be(TaskDisplayStatus.NotAvailable);
    }

    [Fact]
    public void DeriveStatus_RowWithRecheckReason_IsRecheck()
    {
        var rows = new[]
        {
            TaskRows.Complete(OnboardingTaskKey.Facility),
            TaskRows.Complete(OnboardingTaskKey.Server),
            TaskRows.InProgress(OnboardingTaskKey.Poi, draftJson: null, recheckReason: OnboardingTaskKey.Server),
            TaskRows.InProgress(OnboardingTaskKey.Hsloc)
        };

        var states = OnboardingTaskGraph.DeriveStatus(rows, vendorSelected: true);

        var poi = states.Single(s => s.Key == OnboardingTaskKey.Poi);
        poi.Status.Should().Be(TaskDisplayStatus.Recheck);
        poi.RecheckReason.Should().Be(OnboardingTaskKey.Server);
        states.Single(s => s.Key == OnboardingTaskKey.Hsloc).Status.Should().Be(TaskDisplayStatus.InProgress);
    }

    [Fact]
    public void DeriveStatus_InProgressTaskWithFailedEvidence_NeedsAttention()
    {
        var server = TaskRows.InProgress(OnboardingTaskKey.Server, dataHash: "H2");
        server.WorkflowJson = OnboardingTaskWorkflowSerializer.Write(new OnboardingTaskWorkflow
        {
            ConnectionTest = new ConnectionTestEvidence { Success = false, DataHash = "H2", TestedOn = DateTime.UtcNow }
        });

        var states = OnboardingTaskGraph.DeriveStatus([TaskRows.Complete(OnboardingTaskKey.Facility), server], vendorSelected: true);

        states.Single(s => s.Key == OnboardingTaskKey.Server).Status.Should().Be(TaskDisplayStatus.NeedsAttention);
    }

    [Fact]
    public void DeriveStatus_InProgressTaskWithUnreadableWorkflow_IsInProgress()
    {
        var server = TaskRows.InProgress(OnboardingTaskKey.Server, dataHash: "H2");
        server.WorkflowJson = "{not json";

        var states = OnboardingTaskGraph.DeriveStatus([TaskRows.Complete(OnboardingTaskKey.Facility), server], vendorSelected: true);

        states.Single(s => s.Key == OnboardingTaskKey.Server).Status.Should().Be(TaskDisplayStatus.InProgress);
    }

    // A reset names its cause, so Recheck wins over the task's own stale evidence.
    [Fact]
    public void DeriveStatus_RecheckTaskWithOutdatedEvidence_StaysRecheck()
    {
        var poi = TaskRows.InProgress(OnboardingTaskKey.Poi, dataHash: "H2", draftJson: null, recheckReason: OnboardingTaskKey.Server);
        poi.WorkflowJson = OnboardingTaskWorkflowSerializer.Write(new OnboardingTaskWorkflow
        {
            CensusPull = new CensusPullEvidence { AllListsFound = true, DataHash = "H1", PulledOn = DateTime.UtcNow }
        });
        var rows = new[] { TaskRows.Complete(OnboardingTaskKey.Facility), TaskRows.Complete(OnboardingTaskKey.Server), poi };

        var states = OnboardingTaskGraph.DeriveStatus(rows, vendorSelected: true);

        states.Single(s => s.Key == OnboardingTaskKey.Poi).Status.Should().Be(TaskDisplayStatus.Recheck);
    }

    // Pulling a completed task back is the save's job (TasksToReset), not the read's.
    [Fact]
    public void DeriveStatus_CompleteTaskWhosePrerequisiteReopened_StaysComplete()
    {
        var rows = new[]
        {
            TaskRows.Complete(OnboardingTaskKey.Facility),
            TaskRows.InProgress(OnboardingTaskKey.Server),
            TaskRows.Complete(OnboardingTaskKey.Hsloc)
        };

        var states = OnboardingTaskGraph.DeriveStatus(rows, vendorSelected: true);

        states.Single(s => s.Key == OnboardingTaskKey.Hsloc).Status.Should().Be(TaskDisplayStatus.Complete);
    }

    // "Not available" is checked before "re-check": a reset task whose prerequisite is itself back in
    // progress shows as not available, as v4 status() orders it.
    [Fact]
    public void DeriveStatus_ResetTaskWithIncompletePrerequisite_IsNotAvailable()
    {
        var rows = new[]
        {
            TaskRows.Complete(OnboardingTaskKey.Facility),
            TaskRows.InProgress(OnboardingTaskKey.Server, dataHash: "H3"),
            TaskRows.InProgress(OnboardingTaskKey.Poi, draftJson: null, recheckReason: OnboardingTaskKey.Server)
        };

        var states = OnboardingTaskGraph.DeriveStatus(rows, vendorSelected: true);

        states.Single(s => s.Key == OnboardingTaskKey.Poi).Status.Should().Be(TaskDisplayStatus.NotAvailable);
    }
}
