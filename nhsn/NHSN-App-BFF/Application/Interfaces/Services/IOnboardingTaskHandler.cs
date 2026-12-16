using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

/// <summary>
/// Everything task-specific about one auto-saved onboarding task: how its values are checked, how
/// they are fingerprinted, and how they reach and come back from the Link service that owns them.
/// The save rules themselves are the same for every task and live in OnboardingTaskSave.
/// </summary>
public interface IOnboardingTaskHandler
{
    OnboardingTaskKey Key { get; }

    /// <summary>
    /// Parses and checks values sent by the UI. Never throws for bad values: an unparseable body or
    /// a malformed field comes back as <see cref="TaskEvaluation.Errors"/>.
    /// </summary>
    TaskEvaluation Evaluate(JsonElement values);

    /// <summary>Re-evaluates a stored DraftJson, for actions that run against the saved values.</summary>
    TaskEvaluation EvaluateDraft(string draftJson);

    /// <summary>
    /// Reads the task's values back from the Link owner, with the BFF-held fields from
    /// <paramref name="workflow"/> laid over them. Used once DraftJson is null.
    /// </summary>
    Task<TaskEvaluation> ReadFromLinkAsync(string facilityId, OnboardingTaskWorkflow workflow, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes complete values to the Link owner through the Phase 1 gateways.
    /// </summary>
    /// <remarks>
    /// Replaces the whole set each time, so writing the same values again is harmless and a retry
    /// needs no idempotency key. Runs inside the facility write lock.
    /// </remarks>
    Task WriteToLinkAsync(string facilityId, TaskEvaluation evaluation, CancellationToken cancellationToken = default);

    /// <summary>Copies the values Link has no field for into the workflow document.</summary>
    OnboardingTaskWorkflow CaptureWorkflowFields(TaskEvaluation evaluation, OnboardingTaskWorkflow workflow);
}
