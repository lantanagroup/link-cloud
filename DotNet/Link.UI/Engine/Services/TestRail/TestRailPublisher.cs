using System.Text;
using Automation.UI.Models;
using Automation.UI.Models.ApiHealth;
using Automation.UI.Services.ApiHealth;
using Automation.UI.Services.Persistence;
using LantanaGroup.Link.Automation.Link.Models;
using Microsoft.Extensions.Options;

namespace Automation.UI.Services.TestRail;

public sealed class TestRailPublisher(
    IOptions<TestRailOptions> options,
    ITestRailApiClient api,
    IScenarioStore scenarioStore,
    IApiHealthRunStore apiHealthRunStore,
    ApiEndpointRegistry endpointRegistry,
    ILogger<TestRailPublisher> logger) : ITestRailPublisher
{
    /// <summary>
    /// Largest result comment we post. The TestRail result comment is a text field with no
    /// documented maximum. A full run log can still be large enough to fail the result call,
    /// and the attachment is uploaded only after that call succeeds, so the comment stays
    /// inside this size and the log goes in the attachment.
    /// </summary>
    private const int MaxCommentChars = 20_000;

    internal const string LogNotAttachedSentence = "The full log could not be attached.";

    internal const string ResultNotAttachedSentence = "The full result could not be attached.";
    internal const string SharedScenarioRunName = "Link Automation UI - Scenario suite";
    internal const string SharedApiHealthRunName = "Link Automation UI - API Health suite";
    private readonly SemaphoreSlim _sharedRunGate = new(1, 1);
    // Suite id alone is not enough: scenario and API Health may share a suite and still
    // publish to differently named runs.
    private readonly Dictionary<(int SuiteId, string RunName), SharedSuiteRun> _sharedRuns = new();
    private readonly TestRailTargetResolver _targets = new(api, logger);

    public async Task<IReadOnlyList<TestRailRunReference>> PublishScenarioRunAsync(
        ScenarioTestRailPublishRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!request.PublishToTestRail)
            {
                logger.LogDebug(
                    "TestRail publisher skipped for scenario run {RunId}: this run does not publish.",
                    request.RunId);
                return [];
            }

            var opts = options.Value;
            if (!opts.IsConfigured)
            {
                logger.LogDebug("TestRail publisher skipped for scenario run {RunId}: not configured.", request.RunId);
                return [];
            }

            if (!opts.HasScenarioSuite)
            {
                logger.LogWarning(
                    "TestRail publisher skipped for scenario run {RunId}: ScenarioSuiteId is not configured.",
                    request.RunId);
                return [];
            }

            var scenario = request.ScenarioId is Guid scenarioId
                ? await scenarioStore.GetByIdAsync(scenarioId, cancellationToken)
                : null;

            var caseId = TestRailCaseMapper.ResolveScenarioCaseId(
                scenario?.TestRailCaseId,
                scenario?.Id ?? request.ScenarioId,
                scenario?.Name,
                opts.ScenarioCaseIds);

            if (caseId is null)
            {
                logger.LogWarning(
                    "TestRail publisher skipped for scenario run {RunId}: no TestRail case id mapped.",
                    request.RunId);
                return [];
            }

            var statusId = TestRailStatusMapper.FromScenarioStatus(request.Status);
            var attachmentName = $"scenario-run-{request.RunId:D}.log";
            var fullComment = BuildScenarioComment(request);
            var commentFits = fullComment.Length <= MaxCommentChars;
            byte[]? attachment = null;
            if (!commentFits || ShouldAttach(statusId))
                attachment = EncodeAttachment(request.Logs, request.Error);

            // The result is posted before the upload, and a result comment cannot be assumed
            // to change if that upload never lands. Say the file is attached only after it does.
            string comment;
            string? commentAfterAttachment = null;
            if (attachment is null)
            {
                comment = commentFits ? fullComment : Truncate(fullComment);
            }
            else if (!commentFits)
            {
                comment = BuildLogOverflowComment(request, attachmentName, attached: false);
                commentAfterAttachment = BuildLogOverflowComment(request, attachmentName, attached: true);
            }
            else
            {
                comment = WithCouldNotAttach(fullComment, LogNotAttachedSentence);
                commentAfterAttachment = fullComment;
            }

            var elapsed = FormatElapsed(request.StartedAt, request.FinishedAt);
            var result = new TestRailCaseResult
            {
                CaseId = caseId.Value,
                StatusId = statusId,
                Comment = comment,
                CommentAfterAttachment = commentAfterAttachment,
                Elapsed = elapsed,
                Attachment = attachment,
                AttachmentFileName = attachment is null ? null : attachmentName
            };

            var runName = opts.UseSharedRun
                ? SharedScenarioRunName
                : $"Link Automation UI - {request.RunName} - {request.RunId:D}";

            return await PublishResultsAsync(
                opts,
                opts.ScenarioSuiteId,
                opts.ScenarioSuiteName,
                "ScenarioSuiteId",
                opts.SharedScenarioRunId,
                runName,
                [result],
                cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "TestRail publish failed for scenario run {RunId}. Automation run is unaffected.", request.RunId);
            return [];
        }
    }

    public async Task<IReadOnlyList<TestRailRunReference>> PublishApiHealthRunAsync(
        ApiHealthTestRailPublishRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!request.PublishToTestRail)
            {
                logger.LogDebug(
                    "TestRail publisher skipped for API Health run {RunId}: this run does not publish.",
                    request.RunId);
                return [];
            }

            var opts = options.Value;
            if (!opts.IsConfigured)
            {
                logger.LogDebug("TestRail publisher skipped for API Health run {RunId}: not configured.", request.RunId);
                return [];
            }

            if (!opts.HasApiHealthSuite)
            {
                logger.LogWarning(
                    "TestRail publisher skipped for API Health run {RunId}: ApiHealthSuiteId is not configured.",
                    request.RunId);
                return [];
            }

            var definitions = string.Equals(request.Scope, "Service", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(request.ServiceName)
                    ? endpointRegistry.GetByService(request.ServiceName)
                    : endpointRegistry.GetAll();

            var keys = definitions.Select(d => d.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var resultsByKey = keys.Count == 0
                ? new Dictionary<string, ApiTestRunResult>()
                : await apiHealthRunStore.GetLatestResultsForRunAsync(request.RunId, keys, cancellationToken);

            var defByKey = definitions.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
            var caseResults = new List<TestRailCaseResult>();

            if (request.Cancelled)
            {
                // A finished endpoint keeps the status, comment, and attachment a
                // completed run would post. An endpoint that never stored a result
                // is Blocked with the cancel reason and no attachment. Skipped and
                // informational endpoints stay unpublished.
                foreach (var definition in defByKey.Values)
                {
                    resultsByKey.TryGetValue(definition.Key, out var result);
                    if (result?.Skipped == true || definition.IsInformational)
                        continue;

                    if (result is null)
                    {
                        var caseId = TestRailCaseMapper.ResolveApiHealthCaseId(
                            definition.TestRailCaseId,
                            definition.Key,
                            definition.EndpointName,
                            opts.ApiHealthCaseIds);
                        if (caseId is null)
                            continue;

                        caseResults.Add(new TestRailCaseResult
                        {
                            CaseId = caseId.Value,
                            StatusId = TestRailStatusMapper.Blocked,
                            Comment = BuildCancelledEndpointComment(definition, request.Error)
                        });
                        continue;
                    }

                    var finished = BuildFinishedApiHealthResult(opts, definition, result, request.Error);
                    if (finished is not null)
                        caseResults.Add(finished);
                }
            }
            else
            {
                foreach (var (key, result) in resultsByKey)
                {
                    defByKey.TryGetValue(key, out var definition);
                    var finished = BuildFinishedApiHealthResult(opts, definition, result, request.Error);
                    if (finished is not null)
                        caseResults.Add(finished);
                }
            }

            caseResults = CollapseApiHealthResults(caseResults);

            if (caseResults.Count == 0)
            {
                logger.LogInformation(
                    "TestRail publisher skipped for API Health run {RunId}: no mapped TestRail case ids.",
                    request.RunId);
                return [];
            }

            var runName = opts.UseSharedRun
                ? SharedApiHealthRunName
                : $"Link Automation UI - API Health {request.Scope} {request.ServiceName} - {request.RunId:D}".Trim();

            return await PublishResultsAsync(
                opts,
                opts.ApiHealthSuiteId,
                opts.ApiHealthSuiteName,
                "ApiHealthSuiteId",
                opts.SharedApiHealthRunId,
                runName,
                caseResults,
                cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "TestRail publish failed for API Health run {RunId}. Automation run is unaffected.", request.RunId);
            return [];
        }
    }

    /// <summary>
    /// A stored endpoint result, posted the same way a completed run posts it.
    /// The comment says the file was not attached until the upload succeeds.
    /// </summary>
    private static TestRailCaseResult? BuildFinishedApiHealthResult(
        TestRailOptions opts,
        ApiEndpointDefinition? definition,
        ApiTestRunResult result,
        string? runError)
    {
        var caseId = TestRailCaseMapper.ResolveApiHealthCaseId(
            definition?.TestRailCaseId,
            result.EndpointKey,
            result.EndpointName,
            opts.ApiHealthCaseIds);
        if (caseId is null)
            return null;

        var statusId = TestRailStatusMapper.FromApiHealthResult(result.Passed, result.Skipped);
        if (statusId is null)
            return null;

        var cleanComment = BuildApiHealthComment(result, runError);
        var attachment = ShouldAttach(statusId.Value)
            ? Encoding.UTF8.GetBytes(cleanComment ?? result.ErrorMessage ?? "Failed")
            : null;
        var (comment, commentAfterAttachment) = CommentsForAttachment(
            cleanComment,
            attachment is not null,
            ResultNotAttachedSentence);

        return new TestRailCaseResult
        {
            CaseId = caseId.Value,
            StatusId = statusId.Value,
            Comment = comment,
            CommentAfterAttachment = commentAfterAttachment,
            Elapsed = result.DurationMs > 0 ? FormatElapsedMs(result.DurationMs) : null,
            Attachment = attachment,
            AttachmentFileName = attachment is null ? null : $"api-health-{SanitizeFileName(result.EndpointKey)}.txt"
        };
    }

    /// <summary>
    /// A TestRail run has one test per case. Endpoints that share a case id post one result.
    /// When finished endpoints disagree, that result is Failed and the comment names each one.
    /// A Blocked row is an endpoint that never ran, so it does not replace a finished status.
    /// </summary>
    private List<TestRailCaseResult> CollapseApiHealthResults(List<TestRailCaseResult> results)
    {
        var groups = new List<List<TestRailCaseResult>>();
        var indexByCase = new Dictionary<int, int>();
        foreach (var result in results)
        {
            if (!indexByCase.TryGetValue(result.CaseId, out var index))
            {
                index = groups.Count;
                indexByCase[result.CaseId] = index;
                groups.Add([]);
            }

            groups[index].Add(result);
        }

        var collapsed = new List<TestRailCaseResult>(groups.Count);
        foreach (var group in groups)
        {
            if (group.Count == 1)
            {
                collapsed.Add(group[0]);
                continue;
            }

            var posting = group.Any(result => result.StatusId != TestRailStatusMapper.Blocked)
                ? group.Where(result => result.StatusId != TestRailStatusMapper.Blocked).ToList()
                : group;
            if (posting.Count == 1)
            {
                collapsed.Add(posting[0]);
                continue;
            }

            var sameStatus = posting.All(result => result.StatusId == posting[0].StatusId);
            var statusId = sameStatus ? posting[0].StatusId : TestRailStatusMapper.Failed;
            var cleanComment = BuildCollapsedComment(posting, sameStatus);
            byte[]? attachment = null;
            string? attachmentFileName = null;
            // A completed run attaches the combined comment only when the posted
            // status is Failed. Blocked rows are endpoints that never ran.
            if (statusId == TestRailStatusMapper.Failed)
            {
                attachment = Encoding.UTF8.GetBytes(cleanComment ?? "Failed");
                attachmentFileName = $"api-health-c{posting[0].CaseId}.txt";
            }

            var (comment, commentAfterAttachment) = CommentsForAttachment(
                cleanComment,
                attachment is not null,
                ResultNotAttachedSentence);

            logger.LogInformation(
                "TestRail case C{CaseId} is mapped from {EndpointCount} API Health endpoints. Posting one {Status} result.",
                posting[0].CaseId,
                posting.Count,
                StatusLabel(statusId));

            collapsed.Add(new TestRailCaseResult
            {
                CaseId = posting[0].CaseId,
                StatusId = statusId,
                Comment = comment,
                CommentAfterAttachment = commentAfterAttachment,
                Attachment = attachment,
                AttachmentFileName = attachmentFileName
            });
        }

        return collapsed;
    }

    private static string BuildCollapsedComment(List<TestRailCaseResult> group, bool sameStatus)
    {
        var sb = new StringBuilder();
        if (!sameStatus)
        {
            sb.AppendLine("These endpoints mapped to the same TestRail case and did not all pass. Posted as Failed.");
            foreach (var result in group)
                sb.AppendLine($"- {FirstLine(CleanComment(result))}: {StatusLabel(result.StatusId)}");
            sb.AppendLine();
        }

        foreach (var result in group)
        {
            var text = CleanComment(result);
            if (!string.IsNullOrWhiteSpace(text))
            {
                sb.AppendLine(text.Trim());
                sb.AppendLine();
            }
        }

        return Truncate(sb.ToString());
    }

    private static string CleanComment(TestRailCaseResult result) =>
        result.CommentAfterAttachment ?? result.Comment ?? string.Empty;

    private static string FirstLine(string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            return "endpoint";

        var line = comment.Split('\n', 2)[0].Trim();
        return line.Length == 0 ? "endpoint" : line;
    }

    private static string StatusLabel(int statusId) => statusId switch
    {
        TestRailStatusMapper.Passed => "Passed",
        TestRailStatusMapper.Blocked => "Blocked",
        TestRailStatusMapper.Failed => "Failed",
        _ => statusId.ToString()
    };

    private async Task<IReadOnlyList<TestRailRunReference>> PublishResultsAsync(
        TestRailOptions opts,
        int configuredSuiteId,
        string configuredSuiteName,
        string suiteSettingName,
        int? configuredSharedRunId,
        string runName,
        IReadOnlyList<TestRailCaseResult> results,
        CancellationToken cancellationToken)
    {
        var caseIds = results.Select(r => r.CaseId).Distinct().ToList();
        int? runId;
        if (opts.UseSharedRun && configuredSharedRunId is > 0)
        {
            // A pinned run created with include_all false rejects results for cases it does not
            // contain. Read the run and add any missing cases before posting.
            runId = await EnsurePinnedRunAsync(configuredSharedRunId.Value, caseIds, cancellationToken);
        }
        else
        {
            var projectId = await _targets.ResolveProjectIdAsync(opts, cancellationToken);
            if (projectId is null)
                return [];

            var suiteId = await _targets.ResolveSuiteIdAsync(
                projectId.Value,
                configuredSuiteId,
                configuredSuiteName,
                suiteSettingName,
                cancellationToken);
            if (suiteId is null)
                return [];

            runId = await GetOrCreateRunAsync(opts, projectId.Value, suiteId.Value, runName, caseIds, cancellationToken);
        }
        if (runId is null)
            return [];

        IReadOnlyList<TestRailResultDto> posted;
        try
        {
            posted = await api.AddResultsForCasesAsync(runId.Value, results, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "TestRail add_results_for_cases failed for TestRail run {TestRailRunId}.", runId);
            return [];
        }

        TestRailRunReference? captured = null;
        if (posted is { Count: > 0 })
            captured = TestRailRunLinks.Capture(opts.BaseUrl, runId.Value, posted);
        else
        {
            logger.LogWarning(
                "TestRail add_results_for_cases returned no results for TestRail run {TestRailRunId}.",
                runId);
        }

        for (var index = 0; index < results.Count; index++)
        {
            var result = results[index];
            if (result.Attachment is null || result.Attachment.Length == 0)
                continue;

            var postedResult = FindPostedResult(posted, results.Count, index, result.CaseId);
            if (postedResult is null)
            {
                logger.LogWarning(
                    "TestRail attachment skipped for case C{CaseId} in TestRail run {TestRailRunId}: no matching result in the add_results_for_cases response ({ResultCount} results returned).",
                    result.CaseId,
                    runId,
                    posted.Count);
                continue;
            }

            try
            {
                await api.AddAttachmentToResultAsync(
                    postedResult.Id,
                    result.AttachmentFileName ?? "failure.log",
                    result.Attachment,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "TestRail add_attachment_to_result failed for result {ResultId}.", postedResult.Id);
                continue;
            }

            if (result.CommentAfterAttachment is null)
                continue;

            try
            {
                await api.EditResultCommentAsync(
                    postedResult.Id,
                    result.CommentAfterAttachment,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "TestRail edit_result failed for result {ResultId}. The result comment was left unchanged.",
                    postedResult.Id);
            }
        }

        return captured == null ? [] : [captured];
    }

    private async Task<int?> EnsurePinnedRunAsync(
        int runId,
        IReadOnlyList<int> caseIds,
        CancellationToken cancellationToken)
    {
        // Same in-process gate as run creation. Two overlapping updates would each replace case_ids.
        await _sharedRunGate.WaitAsync(cancellationToken);
        try
        {
            var ensured = await EnsureCasesOnRunAsync(runId, caseIds, cancellationToken);
            return ensured?.RunId;
        }
        finally
        {
            _sharedRunGate.Release();
        }
    }

    private async Task<int?> GetOrCreateRunAsync(
        TestRailOptions opts,
        int projectId,
        int suiteId,
        string runName,
        IReadOnlyList<int> caseIds,
        CancellationToken cancellationToken)
    {
        if (!opts.UseSharedRun)
            return await CreateRunAsync(projectId, suiteId, runName, caseIds, cancellationToken);

        // One creator per process. Two publishes finishing together used to each call add_run.
        await _sharedRunGate.WaitAsync(cancellationToken);
        try
        {
            var cacheKey = (suiteId, runName);
            if (_sharedRuns.TryGetValue(cacheKey, out var shared))
            {
                // Re-read the run from TestRail rather than trusting the cache. update_run replaces
                // case_ids, so cases added by another instance or by hand must be kept, and a run that
                // was closed since it was cached must not be reused.
                var refreshed = await EnsureCasesOnRunAsync(shared.RunId, caseIds, cancellationToken);
                if (refreshed is not null)
                {
                    _sharedRuns[cacheKey] = refreshed;
                    return refreshed.RunId;
                }

                _sharedRuns.Remove(cacheKey);
            }

            IReadOnlyList<TestRailRunDetails> openRuns;
            try
            {
                openRuns = await api.GetOpenRunsAsync(projectId, suiteId, cancellationToken) ?? [];
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "TestRail get_runs failed for suite {SuiteId}.", suiteId);
                return null;
            }

            // First match in get_runs order. TestRail lists newer runs first.
            var match = openRuns.FirstOrDefault(run => IsReusableSharedRun(run, suiteId, runName));
            if (match is not null)
            {
                var adopted = await EnsureCasesOnRunAsync(match.Id, caseIds, cancellationToken);
                if (adopted is null)
                    return null;

                _sharedRuns[cacheKey] = adopted;
                logger.LogInformation(
                    "Reusing open TestRail run {TestRailRunId} named {RunName}.",
                    adopted.RunId,
                    runName);
                return adopted.RunId;
            }

            var created = await CreateRunAsync(projectId, suiteId, runName, caseIds, cancellationToken);
            if (created is int runId)
                _sharedRuns[cacheKey] = new SharedSuiteRun(runId, includeAll: false, caseIds);
            return created;
        }
        finally
        {
            _sharedRunGate.Release();
        }
    }

    /// <summary>
    /// Makes sure <paramref name="caseIds"/> are in the run. An include_all run already contains
    /// every case, so it is left unchanged. A selective run is updated with the union of its
    /// current cases and the missing ones. update_run replaces case_ids. A completed run is
    /// rejected, because TestRail does not accept results on it.
    /// </summary>
    private async Task<SharedSuiteRun?> EnsureCasesOnRunAsync(
        int runId,
        IReadOnlyList<int> caseIds,
        CancellationToken cancellationToken)
    {
        TestRailRunDetails? run;
        try
        {
            run = await api.GetRunAsync(runId, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "TestRail get_run failed for run {TestRailRunId}.", runId);
            return null;
        }

        if (run is null || run.Id <= 0)
        {
            logger.LogError("TestRail get_run returned no run for {TestRailRunId}.", runId);
            return null;
        }

        if (run.IsCompleted)
        {
            // TestRail does not accept results or case changes on a closed run.
            logger.LogWarning("TestRail run {TestRailRunId} is completed. Results were not posted.", run.Id);
            return null;
        }

        if (run.IncludeAll)
            return new SharedSuiteRun(run.Id, includeAll: true, caseIds);

        IReadOnlyList<int>? existing;
        try
        {
            existing = await api.GetRunCaseIdsAsync(run.Id, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "TestRail get_tests failed for run {TestRailRunId}.", run.Id);
            return null;
        }

        if (existing is null)
        {
            logger.LogError("TestRail get_tests returned no case list for run {TestRailRunId}.", run.Id);
            return null;
        }

        var have = existing.ToHashSet();
        var missing = caseIds.Where(id => !have.Contains(id)).ToList();
        var union = have.Concat(missing).Distinct().OrderBy(id => id).ToList();
        if (missing.Count > 0)
        {
            try
            {
                await api.UpdateRunCaseIdsAsync(run.Id, union, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "TestRail update_run failed for run {TestRailRunId}.", run.Id);
                return null;
            }
        }

        return new SharedSuiteRun(run.Id, includeAll: false, union);
    }

    private static bool IsReusableSharedRun(TestRailRunDetails run, int suiteId, string runName)
    {
        if (run.Id <= 0 || run.IsCompleted)
            return false;
        if (run.SuiteId > 0 && run.SuiteId != suiteId)
            return false;
        return string.Equals(run.Name.Trim(), runName.Trim(), StringComparison.Ordinal);
    }

    private async Task<int?> CreateRunAsync(
        int projectId,
        int suiteId,
        string runName,
        IReadOnlyList<int> caseIds,
        CancellationToken cancellationToken)
    {
        try
        {
            return await api.AddRunAsync(projectId, suiteId, runName, caseIds, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "TestRail add_run failed for suite {SuiteId}.", suiteId);
            return null;
        }
    }

    private sealed class SharedSuiteRun(int runId, bool includeAll, IReadOnlyList<int> caseIds)
    {
        public int RunId { get; } = runId;
        public bool IncludeAll { get; } = includeAll;
        public HashSet<int> CaseIds { get; } = [.. caseIds];
    }

    /// <summary>
    /// Finds the TestRail result created for a posted case. Matches on case id when the response
    /// carries one, otherwise on position (TestRail returns results in the order they were posted).
    /// </summary>
    internal static TestRailResultDto? FindPostedResult(
        IReadOnlyList<TestRailResultDto> posted,
        int postedCount,
        int index,
        int caseId)
    {
        var byCase = posted.FirstOrDefault(p => p.CaseId == caseId && p.Id > 0);
        if (byCase is not null)
            return byCase;

        if (posted.Count == postedCount && index < posted.Count)
        {
            var byPosition = posted[index];
            if (byPosition.Id > 0 && (byPosition.CaseId <= 0 || byPosition.CaseId == caseId))
                return byPosition;
        }

        return null;
    }

    private static bool ShouldAttach(int statusId) =>
        statusId == TestRailStatusMapper.Failed || statusId == TestRailStatusMapper.Blocked;

    private static string BuildScenarioHeader(ScenarioTestRailPublishRequest request)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Automation.UI scenario run {request.RunId:D}");
        sb.AppendLine($"Status: {request.Status}");
        if (!string.IsNullOrWhiteSpace(request.RunName))
            sb.AppendLine($"Run: {request.RunName}");
        if (!string.IsNullOrWhiteSpace(request.Error))
            sb.AppendLine($"Error: {request.Error}");

        if (request.FailureDetails.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Failure details:");
            foreach (var block in request.FailureDetails)
            {
                sb.AppendLine(block);
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string BuildScenarioComment(ScenarioTestRailPublishRequest request)
    {
        var sb = new StringBuilder(BuildScenarioHeader(request));
        if (request.Logs.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("Logs:");
            foreach (var line in request.Logs)
                sb.AppendLine(line);
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// The comment names the attachment instead of pasting a partial log. A partial log
    /// drops the lines that do not fit, which is the gap this publisher used to ship.
    /// When neither copy of the log is complete, the comment says so.
    /// <paramref name="attached"/> is false on the comment posted with the result. The
    /// attached wording is written only after add_attachment_to_result succeeds.
    /// </summary>
    private static string BuildLogOverflowComment(
        ScenarioTestRailPublishRequest request,
        string attachmentFileName,
        bool attached)
    {
        string logNote;
        if (!attached)
        {
            logNote = request.LogsMayBeIncomplete
                ? $"{LogNotAttachedSentence} Some lines may be missing."
                : LogNotAttachedSentence;
        }
        else
        {
            logNote = request.LogsMayBeIncomplete
                ? $"The log is attached as {attachmentFileName}. Some lines may be missing."
                : $"The complete log is attached as {attachmentFileName}.";
        }

        var note = request.Logs.Count > 0
            ? $"The run log is {request.Logs.Count} lines and does not fit in this result comment. {logNote}"
            : attached
                ? $"The result text does not fit in this result comment. The complete text is attached as {attachmentFileName}."
                : $"The result text does not fit in this result comment. {LogNotAttachedSentence}";
        if (note.Length > MaxCommentChars)
            return note[..MaxCommentChars];

        var header = BuildScenarioHeader(request);
        var combined = header + "\n\n" + note;
        if (combined.Length <= MaxCommentChars)
            return combined;

        const string cutMarker = " [truncated]";
        var roomForHeader = MaxCommentChars - note.Length - 2;
        if (roomForHeader <= cutMarker.Length)
            return note;

        var shortened = header[..(roomForHeader - cutMarker.Length)].TrimEnd() + cutMarker;
        var fitted = shortened + "\n\n" + note;
        return fitted.Length <= MaxCommentChars ? fitted : note;
    }

    private static string BuildCancelledEndpointComment(ApiEndpointDefinition definition, string? runError)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{definition.ServiceName} :: {definition.EndpointName}");
        if (!string.IsNullOrWhiteSpace(runError))
            sb.AppendLine($"Run error: {runError}");
        return Truncate(sb.ToString());
    }

    private static string? BuildApiHealthComment(ApiTestRunResult result, string? runError)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{result.ServiceName} :: {result.EndpointName}");
        var failureBlock = ApiHealthFailureText.Format(result);
        if (!string.IsNullOrWhiteSpace(failureBlock))
        {
            sb.AppendLine();
            sb.AppendLine(failureBlock);
            sb.AppendLine();
        }
        if (result.Skipped)
            sb.AppendLine($"Skipped: {result.SkipReason}");
        if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            sb.AppendLine($"Error: {result.ErrorMessage}");
        if (!string.IsNullOrWhiteSpace(runError))
            sb.AppendLine($"Run error: {runError}");
        if (result.ActualStatusCode.HasValue)
            sb.AppendLine($"HTTP {result.RequestMethod} {result.RequestUrl} → {result.ActualStatusCode} (expected {result.ExpectedStatusCode})");
        if (!string.IsNullOrWhiteSpace(result.TraceId))
            sb.AppendLine($"TraceId: {result.TraceId}");
        if (!string.IsNullOrWhiteSpace(result.ResponseSnippet))
        {
            sb.AppendLine("Response:");
            sb.AppendLine(result.ResponseSnippet);
        }
        else if (!string.IsNullOrWhiteSpace(result.ResponseBody))
        {
            sb.AppendLine("Response:");
            sb.AppendLine(result.ResponseBody);
        }

        return Truncate(sb.ToString());
    }

    private static byte[]? EncodeAttachment(IReadOnlyList<string> logs, string? error)
    {
        if (logs.Count == 0 && string.IsNullOrWhiteSpace(error))
            return null;

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(error))
        {
            sb.AppendLine("Error:");
            sb.AppendLine(error);
            sb.AppendLine();
        }

        foreach (var line in logs)
            sb.AppendLine(line);

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string? FormatElapsed(DateTimeOffset? startedAt, DateTimeOffset? finishedAt)
    {
        if (startedAt is null || finishedAt is null)
            return null;

        var ms = Math.Max(0, (finishedAt.Value - startedAt.Value).TotalMilliseconds);
        return FormatElapsedMs(ms);
    }

    internal static string FormatElapsedMs(double milliseconds)
    {
        var seconds = Math.Max(1, (int)Math.Round(milliseconds / 1000.0));
        if (seconds < 60)
            return $"{seconds}s";

        var minutes = seconds / 60;
        var remainder = seconds % 60;
        return remainder == 0 ? $"{minutes}m" : $"{minutes}m {remainder}s";
    }

    private static (string? Comment, string? CommentAfterAttachment) CommentsForAttachment(
        string? cleanComment,
        bool hasAttachment,
        string failureSentence)
    {
        if (!hasAttachment)
            return (cleanComment, null);

        return (WithCouldNotAttach(cleanComment ?? string.Empty, failureSentence), cleanComment);
    }

    private static string WithCouldNotAttach(string comment, string sentence)
    {
        var trimmed = comment.TrimEnd();
        if (trimmed.Contains(sentence, StringComparison.Ordinal))
            return trimmed.Length <= MaxCommentChars ? trimmed : trimmed[..MaxCommentChars];

        var suffix = trimmed.Length == 0 ? sentence : "\n\n" + sentence;
        if (trimmed.Length + suffix.Length <= MaxCommentChars)
            return trimmed + suffix;

        var room = MaxCommentChars - suffix.Length;
        if (room <= 0)
            return sentence.Length <= MaxCommentChars ? sentence : sentence[..MaxCommentChars];

        return trimmed[..room].TrimEnd() + suffix;
    }

    private static string Truncate(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length <= MaxCommentChars)
            return trimmed;
        return trimmed[..MaxCommentChars];
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        var sanitized = new string(chars);
        return string.IsNullOrWhiteSpace(sanitized) ? "result" : sanitized;
    }
}
