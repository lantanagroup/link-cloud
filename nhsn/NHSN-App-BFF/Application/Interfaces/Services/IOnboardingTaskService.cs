using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

/// <summary>
/// The Phase 2 onboarding tasks for the caller's facility: statuses, values, the auto-save, and the
/// evidence actions completion depends on. Facility comes from the token, so no method takes one.
/// The facility's own settings (EHR vendor, name) are <see cref="IFacilitySettingsService"/>'s.
/// </summary>
public interface IOnboardingTaskService
{
    /// <summary>Every task's derived status, read from BFF tables only.</summary>
    Task<OnboardingTasksResponse> GetTasksAsync(CancellationToken cancellationToken = default);

    /// <summary>One task's values, RowVersion and evidence.</summary>
    Task<OnboardingTaskDetail> GetTaskAsync(OnboardingTaskKey task, CancellationToken cancellationToken = default);

    /// <summary>Every available auto-saved task's values, RowVersion and evidence, for the dashboard.</summary>
    Task<OnboardingTaskDetailsResponse> GetTaskDetailsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The auto-save: validates, then stores a draft or writes complete values to Link, and resets
    /// the dependents of a completed task whose values changed - all under the facility write lock.
    /// </summary>
    /// <remarks>
    /// <paramref name="ifMatch"/> is the RowVersion the caller last received; it must match the row,
    /// and may be null only when the task has never been saved. A retry of the same values gives the
    /// same hash, so it never resets anything twice.
    /// </remarks>
    Task<TaskSaved> SaveTaskAsync(OnboardingTaskKey task, JsonElement values, byte[]? ifMatch, CancellationToken cancellationToken = default);

    /// <summary>Tests the saved Server Connection values and records the result against their hash.</summary>
    Task<ConnectionTestResponse> TestServerConnectionAsync(byte[]? ifMatch, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pulls the census for the saved Patient of Interest List ids and records which lists were found.
    /// </summary>
    /// <remarks>
    /// Writes the six list ids to Data Acquisition first, even while the task is incomplete: Data
    /// Acquisition can only read the lists it has configured. The ids are inert until the completion
    /// fan-out arms Census.
    /// </remarks>
    Task<CensusPullResponse> PullCensusAsync(byte[]? ifMatch, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cerner: saves the SFTP location and the typed credentials, reads the census files with them and
    /// records what was read. The credentials are never stored by the BFF.
    /// </summary>
    Task<CernerCensusResponse> ValidateCernerCensusAsync(SftpCredentialsRequest credentials, byte[]? ifMatch, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the reviewer's answer to the latest census pull. For Cerner, <paramref name="usernameHash"/>
    /// must be the hash of the username the files were read with, or the pull no longer counts.
    /// </summary>
    Task<TaskSaved> ReviewCensusAsync(CensusReviewAnswer answer, string? usernameHash, byte[]? ifMatch, CancellationToken cancellationToken = default);

    /// <summary>
    /// Completes Test FHIR Reports (a report exists) or FHIR Report Status (a report is marked
    /// accurate). Idempotent.
    /// </summary>
    Task<TaskSaved> CompleteTaskAsync(OnboardingTaskKey task, CancellationToken cancellationToken = default);
}
