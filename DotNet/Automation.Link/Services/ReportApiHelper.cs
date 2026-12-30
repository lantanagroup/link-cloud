using Confluent.Kafka;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Factories;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.DataAcq;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Services.Security;
using System.Net;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.Automation.Link.Services;

public class ReportApiHelper
{
    public sealed record ReportTerminalState(
        List<string> EntryPatientIds,
        List<string> SubmittedPatientIds);

    private readonly IReportServiceClient _reportClient;
    private readonly IFacilityServiceClient _facilityClient;
    private readonly ISubmissionServiceClient _submissionClient;
    private readonly IAdminBffIntegrationClient _adminBffClient;
    private readonly IAutomationOutput _output;
    private readonly AutomationConfig _automationConfig;
    private readonly KafkaConnection _kafkaConnection;

    /// <summary>How long a download waits for the report's lifecycle status to allow it. See <see cref="WaitUntilDownloadableAsync"/>.</summary>
    public TimeSpan DownloadReadyTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>How often the report's lifecycle status is read while a download waits for it.</summary>
    public TimeSpan DownloadReadyPollInterval { get; init; } = TimeSpan.FromSeconds(2);

    public ReportApiHelper(
        IReportServiceClient reportClient,
        IFacilityServiceClient facilityClient,
        ISubmissionServiceClient submissionClient,
        IAdminBffIntegrationClient adminBffClient,
        IAutomationOutput output,
        AutomationConfig config,
        KafkaConnection kafkaConnection)
    {
        _reportClient = reportClient;
        _facilityClient = facilityClient;
        _submissionClient = submissionClient;
        _adminBffClient = adminBffClient;
        _output = output;
        _automationConfig = config;
        _kafkaConnection = kafkaConnection;
    }

    public async Task<string> GenerateReportAsync(string facilityId, string measureId, TestScenarioConfig config)
    {
        return await GenerateReportAsync(facilityId, [measureId], config);
    }

    public async Task<string> GenerateReportAsync(string facilityId, List<string> measureIds, TestScenarioConfig config)
    {
        _output.WriteLine($"Generating report with {measureIds.Count} measure(s): [{string.Join(", ", measureIds)}]...");
        var body = new AdHocReportRequest
        {
            BypassSubmission = false,
            StartDate = DateTime.Parse(config.StartDate),
            EndDate = DateTime.Parse(config.EndDate),
            ReportTypes = measureIds,
            PatientIds = config.PatientIds,
            MetricsMode = config.IsMetricsRun ? "performance" : null
        };

        var response = await _facilityClient.GenerateAdhocReportAsync(facilityId, body);

        AutomationInvariant.Require(response.IsSuccessStatusCode && response.Body?.ReportId != null && response.Body.ReportId != Guid.Empty,
            "Expected response to include reportId but received empty payload.");

        return response.Body!.ReportId.ToString();
    }

    /// <summary>
    /// Triggers a regeneration of an existing submitted report.
    /// Returns the new report ID created by the regeneration.
    /// </summary>
    public async Task<string> RegenerateReportAsync(string facilityId, string existingReportId, bool isMetricsRun = false)
    {
        _output.WriteLine($"Regenerating report (facilityId={facilityId}, existingReportId={existingReportId})...");

        var request = new RegenerateReportRequest
        {
            ReportId = existingReportId,
            BypassSubmission = false,
            MetricsMode = isMetricsRun ? "performance" : null
        };

        var response = await _facilityClient.RegenerateReportAsync(facilityId, request);

        AutomationInvariant.Require(response.IsSuccessStatusCode && response.Body?.ReportId != null && response.Body.ReportId != Guid.Empty,
            "Expected regenerate response to include a new reportId but received empty payload.");

        var newReportId = response.Body!.ReportId.ToString();
        _output.WriteLine($"Regeneration initiated. New report ID: {newReportId}");
        return newReportId;
    }

    public async Task<string> StartScheduledReportAsync(
        string facilityId,
        IReadOnlyList<string> reportTypes,
        DateTimeOffset startDateUtc,
        TimeSpan reportDuration,
        Frequency frequency,
        string? reportTrackingId = null,
        bool isMetricsRun = false)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            throw new ArgumentException("facilityId is required.", nameof(facilityId));
        if (reportTypes == null || reportTypes.Count == 0)
            throw new ArgumentException("At least one report type is required.", nameof(reportTypes));

        var trackingId = string.IsNullOrWhiteSpace(reportTrackingId)
            ? Guid.NewGuid().ToString()
            : reportTrackingId.Trim();

        if (!Guid.TryParse(trackingId, out var trackingGuid))
            throw new ArgumentException("reportTrackingId must be a valid Guid.", nameof(reportTrackingId));

        if (reportDuration <= TimeSpan.Zero)
            throw new ArgumentException("reportDuration must be greater than zero.", nameof(reportDuration));

        var endDateUtc = startDateUtc.UtcDateTime.Add(reportDuration);
        if (endDateUtc <= startDateUtc.UtcDateTime)
            throw new ArgumentException("Scheduled report end date must be later than start date.", nameof(reportDuration));

        var producerConfig = new ProducerConfig
        {
            Acks = Acks.All,
            EnableIdempotence = true
        };

        var producerFactory = new KafkaProducerFactory<string, ReportScheduledValue>(_kafkaConnection);
        using var producer = producerFactory.CreateProducer(producerConfig, useOpenTelemetry: false);

        var value = new ReportScheduledValue
        {
            ReportTypes = reportTypes.ToList(),
            Frequency = frequency,
            StartDate = startDateUtc,
            EndDate = new DateTimeOffset(DateTime.SpecifyKind(endDateUtc, DateTimeKind.Utc)),
            ReportTrackingId = trackingGuid
        };

        await producer.ProduceAsync(
            nameof(KafkaTopic.ReportScheduled),
            new Message<string, ReportScheduledValue>
            {
                Key = facilityId,
                Value = value,
                Headers = CreateScheduledReportHeaders(trackingId, isMetricsRun)
            });

        producer.Flush(TimeSpan.FromSeconds(5));

        _output.WriteLine(
            $"Scheduled report event produced via Kafka: reportTrackingId={trackingId}, " +
            $"start={startDateUtc:O}, end={endDateUtc:O}, durationMinutes={reportDuration.TotalMinutes:F0}");
        return trackingId;
    }

    private static Headers CreateScheduledReportHeaders(string trackingId, bool isMetricsRun)
    {
        var headers = new Headers
        {
            { "X-Correlation-Id", System.Text.Encoding.ASCII.GetBytes(trackingId) }
        };
        if (isMetricsRun)
        {
            KafkaHeaderHelper.SetMetricsMode(headers, "performance");
        }

        return headers;
    }

    /// <summary>
    /// Waits until the scheduled report identified by <paramref name="reportTrackingId"/> has been
    /// persisted by the Report service. The ReportScheduled integration event is processed
    /// asynchronously, so the schedule record does not exist the instant
    /// <see cref="StartScheduledReportAsync"/> returns. The tracking id becomes the schedule's Id,
    /// so a by-id lookup returns 404 until the record is committed. Publishing census snapshots
    /// before this barrier lets Census emit PatientEvents that reach Report's PatientEventListener
    /// before the schedule exists, throwing "No Scheduled Reports found for facilityId ...".
    /// </summary>
    public async Task<ReportScheduleApiModel> WaitForScheduledReportAsync(
        string reportTrackingId,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        string? facilityId = null,
        IPipelineAbortRegistry? abortRegistry = null)
    {
        if (!Guid.TryParse(reportTrackingId, out _))
            throw new ArgumentException("reportTrackingId must be a valid Guid.", nameof(reportTrackingId));

        var effectiveTimeout = timeout ?? TimeSpan.FromMinutes(2);
        var pollingInterval = TimeSpan.FromSeconds(2);
        var start = DateTime.UtcNow;
        int? lastStatusCode = null;
        string? lastBody = null;

        _output.WriteLine($"Waiting for scheduled report {reportTrackingId} to be persisted before publishing census snapshots...");

        while (DateTime.UtcNow - start < effectiveTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var response = await _reportClient.GetScheduleAsync(reportTrackingId, cancellationToken);
            if (response.IsSuccessStatusCode && response.Body != null)
            {
                var elapsed = (DateTime.UtcNow - start).TotalSeconds;
                _output.WriteLine($"Scheduled report {reportTrackingId} is persisted (after {elapsed:F0}s).");
                return response.Body;
            }

            lastStatusCode = response.StatusCode;
            lastBody = response.RawBody;

            await Task.Delay(pollingInterval, cancellationToken);
        }

        bool? facilityAborted = null;
        if (abortRegistry != null && !string.IsNullOrWhiteSpace(facilityId))
        {
            try
            {
                facilityAborted = await abortRegistry.IsAbortedAsync(facilityId, reportId: null, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _output.WriteLine($"Could not read the facility abort flag: {ex.Message}");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        throw new TimeoutException(
            DescribeScheduledReportNotPersisted(
                reportTrackingId,
                effectiveTimeout,
                lastStatusCode,
                lastBody,
                facilityId,
                facilityAborted));
    }

    /// <summary>
    /// Explains a schedule lookup that never succeeded. The id is the schedule id
    /// the Report service stores when it consumes ReportScheduled.
    /// </summary>
    internal static string DescribeScheduledReportNotPersisted(
        string reportTrackingId,
        TimeSpan timeout,
        int? lastStatusCode,
        string? lastBody,
        string? facilityId = null,
        bool? facilityAborted = null)
    {
        var status = lastStatusCode.HasValue ? $"HTTP {lastStatusCode.Value}" : "no response";
        var detail = SummarizeLookupBody(lastBody);
        var bodyClause = string.IsNullOrEmpty(detail) ? string.Empty : $" Response: {detail}.";
        var safeFacility = string.IsNullOrWhiteSpace(facilityId)
            ? "the facility"
            : HtmlInputSanitizer.Sanitize(facilityId.Trim());

        var abortClause = facilityAborted switch
        {
            true => $" Facility '{safeFacility}' is still aborted, so ReportScheduledListener skips the ReportScheduled event and does not store the schedule.",
            false => " The facility abort flag was not set when the wait ended.",
            _ => string.Empty
        };

        return
            $"Scheduled report {reportTrackingId} was not persisted within {timeout.TotalSeconds:F0}s.{abortClause} " +
            "Census snapshots were not published to avoid a 'No Scheduled Reports found' race. " +
            $"Checked GET /api/schedules/{reportTrackingId}; last response was {status}.{bodyClause} " +
            "The Report service creates that row when it consumes the ReportScheduled event. " +
            "It skips the event when that facility or that report id is aborted, and it does not store an invalid event or an id that already exists (those go to the ReportScheduled error topic). " +
            "Check Report service logs for ReportScheduledListener and that error topic.";
    }

    private static string SummarizeLookupBody(string? rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
            return string.Empty;

        var sanitized = HtmlInputSanitizer.Sanitize(rawBody).ReplaceLineEndings(" ").Trim();
        if (sanitized.Length <= 180)
            return sanitized;

        return sanitized[..180];
    }

    public async Task PublishPatientListAcquiredAsync(
        string facilityId,
        string reportTrackingId,
        IReadOnlyList<string>? admitPatientIds,
        IReadOnlyList<string>? dischargePatientIds)
    {
        if (!Guid.TryParse(reportTrackingId, out var trackingGuid))
            throw new ArgumentException("reportTrackingId must be a valid Guid.", nameof(reportTrackingId));

        var admits = admitPatientIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList() ?? [];
        var discharges = dischargePatientIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList() ?? [];
        if (admits.Count == 0 && discharges.Count == 0)
            return;

        // Census validator requires exactly 6 lists: Admit/Discharge x 3 timeframes,
        // each unique and present even when empty.
        var patientLists = new List<PatientListItem>
        {
            new()
            {
                ListType = ListType.Admit,
                TimeFrame = TimeFrame.LessThan24Hours,
                PatientIds = new List<string>()
            },
            new()
            {
                ListType = ListType.Admit,
                TimeFrame = TimeFrame.Between24To48Hours,
                PatientIds = new List<string>()
            },
            new()
            {
                ListType = ListType.Admit,
                TimeFrame = TimeFrame.MoreThan48Hours,
                PatientIds = admits
            },
            new()
            {
                ListType = ListType.Discharge,
                TimeFrame = TimeFrame.LessThan24Hours,
                PatientIds = discharges
            },
            new()
            {
                ListType = ListType.Discharge,
                TimeFrame = TimeFrame.Between24To48Hours,
                PatientIds = new List<string>()
            },
            new()
            {
                ListType = ListType.Discharge,
                TimeFrame = TimeFrame.MoreThan48Hours,
                PatientIds = new List<string>()
            }
        };

        var response = await _adminBffClient.CreatePatientListAcquiredAsync(
            facilityId,
            patientLists,
            trackingGuid);
        AutomationInvariant.Require(response.IsSuccessStatusCode,
            $"Failed to produce PatientListAcquired event for report '{reportTrackingId}'. HTTP {response.StatusCode}: {response.RawBody}");

        _output.WriteLine($"PatientListAcquired event produced: admits={admits.Count}, discharges={discharges.Count}, reportTrackingId={reportTrackingId}");
    }

    public async Task<bool> CheckSubmissionStatusAsync(
        string reportId,
        TestScenarioConfig config,
        BackgroundDiagnosticsMonitor? diagnostics = null,
        CancellationToken cancellationToken = default)
    {
        var pollingInterval = TimeSpan.FromSeconds(Math.Max(1, config.PollingIntervalSeconds));
        var hardTimeout = GetEffectiveSubmissionTimeout(config);
        var timeoutLabel = hardTimeout == TimeSpan.MaxValue ? "no timeout" : $"hard timeout={hardTimeout.TotalSeconds:F0}s";

        // -------------------------------------------------------------------
        //  Phase 1: Wait for ReportEntriesCreated milestone
        //  Start schedule polling as soon as report entries exist, instead of
        //  waiting for downstream milestones that can be noisy during
        //  regenerate/no-data-acquisition scenarios.
        // -------------------------------------------------------------------
        if (diagnostics != null)
        {
            var milestoneToAwait = "ReportEntriesCreated";
            _output.WriteLine($"Waiting for pipeline milestone '{milestoneToAwait}' before polling submission (reportId={reportId}, {timeoutLabel})...");

            var milestoneReached = false;
            var milestonePhaseStart = DateTime.UtcNow;
            var milestoneDeadline = hardTimeout == TimeSpan.MaxValue
                ? DateTime.MaxValue
                : milestonePhaseStart + hardTimeout;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!AdvanceDeadline(diagnostics, ref milestonePhaseStart, hardTimeout, ref milestoneDeadline))
                    break;
                if (diagnostics.HasCriticalFailure)
                {
                    _output.WriteLine("[EARLY EXIT] Background diagnostics detected a critical failure before submission polling.");
                    _output.WriteLine("Review the [DIAG] entries above for details on the root cause.");
                    return false;
                }

                if (diagnostics.HasReachedMilestone(milestoneToAwait))
                {
                    milestoneReached = true;
                    var elapsed = (DateTime.UtcNow - milestonePhaseStart).TotalSeconds;
                    _output.WriteLine($"Milestone '{milestoneToAwait}' reached after {elapsed:F0}s.");
                    break;
                }

                // Entryless scheduled runs are valid when prediction says no
                // patients should participate. In that case the report can reach a terminal
                // status without ever emitting ReportEntriesCreated.
                var scheduleProbe = await _reportClient.GetScheduleAsync(reportId, cancellationToken);
                if (scheduleProbe.IsSuccessStatusCode
                    && scheduleProbe.Body?.Status.IsTerminal() == true)
                {
                    milestoneReached = true;
                    var elapsed = (DateTime.UtcNow - milestonePhaseStart).TotalSeconds;
                    _output.WriteLine(
                        $"Milestone '{milestoneToAwait}' was not observed, but report is already terminal ({scheduleProbe.Body.Status}) after {elapsed:F0}s. Continuing.");
                    break;
                }

                await Task.Delay(pollingInterval, cancellationToken);
            }

            if (diagnostics.HasCriticalFailure)
            {
                _output.WriteLine("[EARLY EXIT] Background diagnostics detected a critical failure before submission polling.");
                _output.WriteLine("Review the [DIAG] entries above for details on the root cause.");
                return false;
            }

            if (!milestoneReached)
            {
                _output.WriteLine($"Milestone '{milestoneToAwait}' was not reached before timeout.");
                return false;
            }
        }

        // -------------------------------------------------------------------
        //  Phase 2: Poll the Report API for Submitted status
        //  Prefer state-based completion: if diagnostics already reports
        //  SubmissionCompleted, return success immediately.
        //  Otherwise poll schedule status until submitted / critical failure /
        //  hard timeout.
        // -------------------------------------------------------------------
        if (diagnostics?.HasReachedMilestone("SubmissionCompleted") == true)
        {
            if (diagnostics.HasCriticalFailure)
            {
                _output.WriteLine(
                    "[EARLY EXIT] Background diagnostics detected a critical failure.");
                return false;
            }

            _output.WriteLine(
                "Submission milestone already reached. Skipping schedule polling.");

            return true;
        }

        _output.WriteLine($"Polling for report submission (reportId={reportId}, {timeoutLabel})...");

        string? lastStatus = null;
        var submissionPhaseStart = DateTime.UtcNow;
        var submissionDeadline = hardTimeout == TimeSpan.MaxValue
            ? DateTime.MaxValue
            : submissionPhaseStart + hardTimeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!AdvanceDeadline(diagnostics, ref submissionPhaseStart, hardTimeout, ref submissionDeadline))
                break;
            if (diagnostics?.HasCriticalFailure == true)
            {
                _output.WriteLine("[EARLY EXIT] Background diagnostics detected a critical failure — aborting poll loop.");
                _output.WriteLine("Review the [DIAG] entries above for details on the root cause.");
                return false;
            }

            if (diagnostics?.HasReachedMilestone("SubmissionCompleted") == true)
            {
                var elapsedMilestone = (DateTime.UtcNow - submissionPhaseStart).TotalSeconds;
                _output.WriteLine($"Submission milestone reached after {elapsedMilestone:F0}s of status polling.");
                return true;
            }

            string currentStatus;
            var response = await _reportClient.GetScheduleAsync(reportId, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == (int)HttpStatusCode.NotFound)
                {
                    currentStatus = "not found";
                }
                else
                {
                    AutomationInvariant.Require(false,
                        $"GetSchedule failed during submission polling with status {response.StatusCode}." +
                        (!string.IsNullOrWhiteSpace(response.RawBody) ? $" Body: {response.RawBody}" : string.Empty));
                    return false;
                }
            }
            else if (response.Body == null)
            {
                currentStatus = "not found";
            }
            else
            {
                currentStatus = response.Body.Status.ToString() ?? "unknown";

                if (string.Equals(currentStatus, "Submitted", StringComparison.OrdinalIgnoreCase))
                {
                    if (diagnostics?.HasCriticalFailure == true)
                    {
                        _output.WriteLine(
                            "[EARLY EXIT] Background diagnostics detected a critical failure.");
                        return false;
                    }

                    var elapsed = (DateTime.UtcNow - submissionPhaseStart).TotalSeconds;

                    _output.WriteLine(
                        $"Report submitted (after {elapsed:F0}s of status polling).");

                    return true;
                }
            }

            if (currentStatus != lastStatus)
            {
                _output.WriteLine($"[Poll] Report status: {currentStatus}");
                lastStatus = currentStatus;
            }

            await Task.Delay(pollingInterval, cancellationToken);
        }

        _output.WriteLine($"Report {reportId} was not submitted before timeout.");
        return false;
    }

    public async Task<ReportTerminalState> WaitForTerminalReportStateAsync(
        string reportId,
        TimeSpan? timeout = null,
        bool allowEntrylessTerminal = false,
        CancellationToken cancellationToken = default)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromMinutes(2);
        var pollingInterval = TimeSpan.FromSeconds(2);
        var start = DateTime.UtcNow;
        string? lastState = null;

        _output.WriteLine($"Waiting for report {reportId} to reach a terminal state before artifact validation...");

        while (DateTime.UtcNow - start < effectiveTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var scheduleResponse = await _reportClient.GetScheduleAsync(reportId, cancellationToken);
            if (!scheduleResponse.IsSuccessStatusCode || scheduleResponse.Body == null)
            {
                await Task.Delay(pollingInterval, cancellationToken);
                continue;
            }

            var entriesResponse = await _reportClient.GetEntriesByScheduleAsync(reportId, cancellationToken);
            if (!entriesResponse.IsSuccessStatusCode || entriesResponse.Body == null)
            {
                if (allowEntrylessTerminal
                    && scheduleResponse.Body.Status.IsTerminal())
                {
                    _output.WriteLine(
                        $"Report {reportId} reached terminal status {scheduleResponse.Body.Status} with no report-entry payload available; treating as terminal entryless report.");
                    return new ReportTerminalState([], []);
                }

                await Task.Delay(pollingInterval, cancellationToken);
                continue;
            }

            var entries = entriesResponse.Body;
            var hasIncompleteEntries = entries.Any(e => !IsTerminalEntry(e));

            var state = $"status={scheduleResponse.Body.Status}, entries={entries.Count}, incomplete={(hasIncompleteEntries ? "yes" : "no")}";
            if (!string.Equals(state, lastState, StringComparison.Ordinal))
            {
                _output.WriteLine($"[Poll] Waiting for terminal report state: {state}");
                lastState = state;
            }

            if (scheduleResponse.Body.Status.IsTerminal() && !hasIncompleteEntries)
            {
                var entryPatientIds = entries
                    .Select(e => e.PatientId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                var submittedPatientIds = entries
                    .Where(e => e.SubmissionStatus == SubmissionStatus.Submitted)
                    .Select(e => e.PatientId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                _output.WriteLine(
                    $"Report {reportId} terminal state reached: entries={entryPatientIds.Count}, submittedPatients={submittedPatientIds.Count}.");

                return new ReportTerminalState(entryPatientIds, submittedPatientIds);
            }

            await Task.Delay(pollingInterval, cancellationToken);
        }

        throw new TimeoutException(
            $"Report {reportId} did not reach terminal state within {effectiveTimeout.TotalSeconds:F0}s.");
    }

    private static bool IsTerminalEntry(ReportEntryApiModel entry)
    {
        var reportingTerminal = entry.ReportingStatus is ReportingStatus.NotReportable
            or ReportingStatus.PassedValidation
            or ReportingStatus.FailedValidation;

        var submissionTerminal = entry.SubmissionStatus is SubmissionStatus.Submitted
            or SubmissionStatus.NotEligable
            or SubmissionStatus.NotSubmitted;

        return reportingTerminal && submissionTerminal;
    }

    public static TimeSpan GetEffectiveSubmissionTimeout(TestScenarioConfig config)
    {
        if (config.MaxPollingDurationMinutes <= 0)
            return TimeSpan.MaxValue;

        // Adaptive lower bound to avoid premature timeout on high-volume tests.
        // Example: 1000 patients => at least ~20 minutes.
        // Large single-patient resource counts are handled by the DA keep-alive
        // (resource-count growth slides this deadline) rather than a bigger static floor.
        var adaptiveFloor = TimeSpan.FromSeconds(Math.Max(300, config.PatientIds.Count * 1.2));
        return config.MaxPollingDuration > adaptiveFloor
            ? config.MaxPollingDuration
            : adaptiveFloor;
    }

    private bool _validationHoldActive;

    /// <summary>
    /// A drained validation queue starts the configured timeout again.
    /// A queue that went quiet with patients still pending keeps the deadline it already has.
    /// </summary>
    public static bool ShouldRearmTimeoutAfterValidationHold(int pendingValidationCount)
        => pendingValidationCount == 0;

    /// <summary>
    /// Keeps the poll alive. Validation that is still working has no timeout.
    /// When that queue drains, the configured hard timeout starts again for
    /// whatever work is left. A quiet queue that still has pending patients
    /// does not get a new full timeout. Other in-flight acquisition can still
    /// extend a deadline, and that path remains capped.
    /// </summary>
    private bool AdvanceDeadline(
        BackgroundDiagnosticsMonitor? diagnostics,
        ref DateTime phaseStart,
        TimeSpan hardTimeout,
        ref DateTime deadline)
    {
        var validationProgress = diagnostics?.GetValidationProgress()
            ?? new LantanaGroup.Automation.Helpers.ValidationProgressSnapshot(false, 0);
        var validationOngoing = validationProgress.Ongoing;
        var pendingValidationCount = validationProgress.Pending;
        if (validationOngoing)
        {
            _validationHoldActive = true;
        }
        else if (_validationHoldActive && hardTimeout != TimeSpan.MaxValue && hardTimeout > TimeSpan.Zero)
        {
            _validationHoldActive = false;
            if (ShouldRearmTimeoutAfterValidationHold(pendingValidationCount))
            {
                phaseStart = DateTime.UtcNow;
                deadline = phaseStart + hardTimeout;
                _output.WriteLine("[DIAG] Validation finished. The configured timeout applies to the rest of the run.");
            }
            else
            {
                _output.WriteLine(
                    $"[DIAG] Validation has been quiet with {pendingValidationCount} patients still pending. The existing deadline applies.");
            }
        }

        var hasProgress = diagnostics?.HasRecentAcquisitionProgress(AcquisitionActivityTracker.ProgressWindow) == true;
        var decision = AcquisitionActivityTracker.Decide(
            DateTime.UtcNow,
            phaseStart,
            hardTimeout,
            deadline,
            validationOngoing,
            hasProgress);

        deadline = decision.Deadline;
        if (decision.HeldForValidation)
        {
            _validationHoldActive = true;
            _output.WriteLine(
                $"[DIAG] Validation is still working ({pendingValidationCount} patients open). " +
                "This run will not time out while validation is in progress.");
            return true;
        }

        if (decision.ExtendedBy > TimeSpan.Zero)
        {
            _output.WriteLine(
                $"[DIAG] Keep-alive: acquisition still progressing " +
                $"({diagnostics!.AcquisitionResourcesAcquired} resources acquired). " +
                $"Extending poll deadline by {decision.ExtendedBy.TotalSeconds:F0}s.");
        }

        return decision.Continue;
    }

    /// <summary>
    /// Streams the submission ZIP to a temp file. The returned package reads
    /// one entry at a time. Dispose it before downloading another package so
    /// the two censuses are not in memory together.
    /// </summary>
    /// <summary>
    /// Waits until the Submission service will allow the report's download.
    /// </summary>
    /// <remarks>
    /// Submission decides by the report's lifecycle status and its completed date
    /// (<see cref="ReportStatusRules.CanDownload"/>). The Report service recalculates that status with a job
    /// every 30 seconds, so it can trail the older status the callers of the download wait on, and a download
    /// asked for in that gap is refused with 409. The wait is bounded: when it runs out, or the schedule
    /// cannot be read, the download is attempted anyway and its own answer says what is wrong.
    /// </remarks>
    private async Task WaitUntilDownloadableAsync(string reportId, CancellationToken cancellationToken)
    {
        var start = DateTime.UtcNow;
        var waited = false;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var response = await _reportClient.GetScheduleAsync(reportId, cancellationToken);
            if (!response.IsSuccessStatusCode || response.Body == null)
                return;

            if (ReportStatusRules.CanDownload(response.Body.ReportStatus, response.Body.CompletedDate))
            {
                if (waited)
                    _output.WriteLine($"Report {reportId} can be downloaded (after {(DateTime.UtcNow - start).TotalSeconds:F0}s).");
                return;
            }

            if (DateTime.UtcNow - start >= DownloadReadyTimeout)
            {
                _output.WriteLine(
                    $"Report {reportId} still has report status {response.Body.ReportStatus?.ToString() ?? "not recorded"} " +
                    $"after {DownloadReadyTimeout.TotalSeconds:F0}s; attempting the download anyway.");
                return;
            }

            if (!waited)
            {
                _output.WriteLine(
                    $"Waiting for report {reportId} to reach a downloadable report status " +
                    $"(now {response.Body.ReportStatus?.ToString() ?? "not recorded"})...");
                waited = true;
            }

            await Task.Delay(DownloadReadyPollInterval, cancellationToken);
        }
    }

    public async Task<ReportPackage> DownloadReportAsync(
        string facilityId,
        string reportId,
        TestScenarioConfig config,
        bool external = true,
        CancellationToken cancellationToken = default)
    {
        await WaitUntilDownloadableAsync(reportId, cancellationToken);

        _output.WriteLine($"Downloading report {reportId}...");

        var tempPath = ReportPackage.CreateTempPath();
        string? savedPath = null;
        try
        {
            int statusCode;
            await using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                var result = await _submissionClient.CopySubmissionAsync(
                    facilityId, reportId, file, external, cancellationToken);
                statusCode = result.StatusCode;
                AutomationInvariant.Require(result.IsSuccess, $"Download failed with status {statusCode}");
            }

            AutomationInvariant.Require(
                ReportPackage.HasZipHeader(tempPath),
                $"Download payload was not a ZIP (status {statusCode}).");

            if (!string.IsNullOrEmpty(_automationConfig.DownloadPath))
            {
                if (!Directory.Exists(_automationConfig.DownloadPath))
                    Directory.CreateDirectory(_automationConfig.DownloadPath);

                savedPath = Path.Combine(_automationConfig.DownloadPath, config.DownloadFileName);
                await using (var source = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous))
                await using (var destination = new FileStream(savedPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                {
                    await source.CopyToAsync(destination, 81920, cancellationToken);
                }

                _output.WriteLine($"Report downloaded to {savedPath}");
            }

            return ReportPackage.Open(tempPath, deleteOnDispose: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (IOException)
            {
                // The caller's exception is the one that matters.
            }

            if (!string.IsNullOrEmpty(savedPath))
            {
                try
                {
                    if (File.Exists(savedPath))
                        File.Delete(savedPath);
                }
                catch (IOException)
                {
                }
            }

            throw;
        }
    }
}
