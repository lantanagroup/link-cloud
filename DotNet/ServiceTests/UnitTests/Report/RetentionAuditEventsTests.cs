using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;

namespace UnitTests.Report;

/// <summary>
/// Covers the audit events built from a cleanup record: what the request event and a report's outcome event
/// say, and which reports are owed an event after their results change or their last participant answers.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionAuditEventsTests
{
    private const RetentionCleanupResultStatus Pending = RetentionCleanupResultStatus.Pending;
    private const RetentionCleanupResultStatus Completed = RetentionCleanupResultStatus.Completed;
    private const RetentionCleanupResultStatus Failed = RetentionCleanupResultStatus.Failed;

    private static readonly DateTimeOffset Started = new(2026, 11, 5, 2, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Answered = Started.AddMinutes(3);
    private static readonly DateTimeOffset Now = Started.AddMinutes(5);
    private static readonly DateTimeOffset Cutoff = new(2024, 11, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Requested_ScheduledCleanup_SaysWhoAskedAndForWhat()
    {
        var cleanup = Cleanup(reportCount: 2);

        var auditEvent = RetentionAuditEvents.Requested(cleanup, Now);

        Assert.Null(auditEvent.FacilityId);
        Assert.Null(auditEvent.ServiceName);
        Assert.Equal(cleanup.Id.ToString(), auditEvent.CorrelationId);
        Assert.Equal(Now.UtcDateTime, auditEvent.EventDate);
        Assert.Equal("SystemUser", auditEvent.UserId);
        Assert.Equal("SystemUser", auditEvent.User);
        Assert.Equal(AuditEventType.Create, auditEvent.Action);
        Assert.Equal(RetentionAuditEvents.CleanupResource, auditEvent.Resource);
        Assert.Equal(cleanup.Id.ToString(), auditEvent.ResourceId);
        Assert.Equal($"Retention cleanup {cleanup.Id} requested: trigger Scheduled; mode Scrub; cutoff " +
                     "2024-11-01T00:00:00Z; window 24 Months; 2 reports.",
                     auditEvent.Notes);
    }

    [Fact]
    public void Requested_SingleReportPurge_NamesThePersonAndTheReportAndNoWindow()
    {
        var cleanup = Cleanup(reportCount: 1, window: null);
        cleanup.InitiatedBy = RetentionInitiatedBy.SingleReport;
        cleanup.Mode = RetentionMode.Purge;
        cleanup.InitiatedByUserId = "4f1c";
        cleanup.InitiatedByUserName = "Jane Admin";

        var auditEvent = RetentionAuditEvents.Requested(cleanup, Now);

        Assert.Equal("4f1c", auditEvent.UserId);
        Assert.Equal("Jane Admin", auditEvent.User);
        Assert.Equal($"Retention cleanup {cleanup.Id} requested: trigger SingleReport; mode Purge; cutoff " +
                     $"2024-11-01T00:00:00Z; no window; report {cleanup.Reports.Single().ReportScheduleId}.",
                     auditEvent.Notes);
    }

    [Fact]
    public void Requested_ReportsWithDifferentWindows_ListsEachWindowOnce()
    {
        var cleanup = Cleanup(reportCount: 3);
        cleanup.Reports.First().RetentionWindowUnit = RetentionWindowUnit.Days;
        cleanup.Reports.First().RetentionWindowCount = 90;

        var auditEvent = RetentionAuditEvents.Requested(cleanup, Now);

        Assert.Contains("; windows 24 Months, 90 Days; 3 reports.", auditEvent.Notes);
    }

    [Fact]
    public void ReportOutcomes_MixedResults_FollowsTheReportScopedParticipantsOnly()
    {
        var cleanup = Cleanup(reportCount: 3);
        var reports = cleanup.Reports.ToList();
        AddParticipant(cleanup, "Report", (reports[0], Completed), (reports[1], Completed), (reports[2], Pending));
        AddParticipant(cleanup, "MeasureEval", (reports[0], Completed), (reports[1], Failed), (reports[2], Pending));
        AddCutoffParticipant(cleanup, "Audit", Failed);

        var outcomes = RetentionAuditEvents.ReportOutcomes(cleanup);

        Assert.Equal(new RetentionReportStanding(RetentionReportOutcome.Completed, AllAnswered: true),
                     outcomes[reports[0].Id]);
        Assert.Equal(new RetentionReportStanding(RetentionReportOutcome.Failed, AllAnswered: true),
                     outcomes[reports[1].Id]);
        Assert.Equal(new RetentionReportStanding(null, AllAnswered: false), outcomes[reports[2].Id]);
    }

    [Fact]
    public void ReportOutcomes_FailedWithAParticipantPending_IsNotAllAnswered()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        AddParticipant(cleanup, "Report", (report, Failed));
        AddParticipant(cleanup, "MeasureEval", (report, Pending));

        var standing = RetentionAuditEvents.ReportOutcomes(cleanup)[report.Id];

        Assert.Equal(new RetentionReportStanding(RetentionReportOutcome.Failed, AllAnswered: false), standing);
    }

    [Fact]
    public void ReportOutcomes_ReportWithNoResults_HasNoOutcomeAndIsNotAllAnswered()
    {
        var cleanup = Cleanup(reportCount: 1);

        var standing = RetentionAuditEvents.ReportOutcomes(cleanup)[cleanup.Reports.Single().Id];

        Assert.Equal(new RetentionReportStanding(null, AllAnswered: false), standing);
    }

    [Fact]
    public void ChangedReportOutcomes_NothingChanged_OwesNothing()
    {
        var cleanup = Cleanup(reportCount: 2);
        var reports = cleanup.Reports.ToList();
        AddParticipant(cleanup, "Report", (reports[0], Completed), (reports[1], Pending));
        var before = RetentionAuditEvents.ReportOutcomes(cleanup);

        Assert.Empty(RetentionAuditEvents.ChangedReportOutcomes(cleanup, before, Now));
    }

    [Fact]
    public void ChangedReportOutcomes_OneReportSettled_OwesOnlyThatReport()
    {
        var cleanup = Cleanup(reportCount: 2);
        var reports = cleanup.Reports.ToList();
        var participant = AddParticipant(cleanup, "Report", (reports[0], Completed), (reports[1], Pending));
        var before = RetentionAuditEvents.ReportOutcomes(cleanup);

        Answer(participant.Results.Single(r => r.RetentionCleanupReportId == reports[1].Id), Completed, 4);
        var owed = RetentionAuditEvents.ChangedReportOutcomes(cleanup, before, Now);

        var auditEvent = Assert.Single(owed);
        Assert.Equal(reports[1].ReportScheduleId.ToString(), auditEvent.ResourceId);
    }

    [Fact]
    public void ChangedReportOutcomes_FailedBecomesCompleted_OwesTheNewOutcome()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        var participant = AddParticipant(cleanup, "MeasureEval", (report, Failed));
        var before = RetentionAuditEvents.ReportOutcomes(cleanup);

        Answer(participant.Results.Single(), Completed, 9);
        var owed = RetentionAuditEvents.ChangedReportOutcomes(cleanup, before, Now);

        Assert.Contains("was scrubbed", Assert.Single(owed).Notes);
    }

    [Fact]
    public void ChangedReportOutcomes_FailedReportGetsAnAnswerButNotItsLast_OwesNothing()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        AddParticipant(cleanup, "Report", (report, Failed));
        var answering = AddParticipant(cleanup, "MeasureEval", (report, Pending));
        AddParticipant(cleanup, "Validation", (report, Pending));
        var before = RetentionAuditEvents.ReportOutcomes(cleanup);

        Answer(answering.Results.Single(), Completed, 3);

        Assert.Empty(RetentionAuditEvents.ChangedReportOutcomes(cleanup, before, Now));
    }

    [Theory]
    [InlineData(RetentionCleanupResultStatus.Completed, "MeasureEval: Completed, 3 records")]
    [InlineData(RetentionCleanupResultStatus.Failed, "MeasureEval: Failed, 3 records")]
    public void ChangedReportOutcomes_FailedReportGetsItsLastAnswer_OwesTheWholePicture(
        RetentionCleanupResultStatus lastAnswer, string expected)
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        AddParticipant(cleanup, "Report", (report, Failed));
        var answering = AddParticipant(cleanup, "MeasureEval", (report, Pending));
        var before = RetentionAuditEvents.ReportOutcomes(cleanup);

        Answer(answering.Results.Single(), lastAnswer, 3);
        var owed = RetentionAuditEvents.ChangedReportOutcomes(cleanup, before, Now);

        var notes = Assert.Single(owed).Notes;
        Assert.Contains("could not be scrubbed", notes);
        Assert.Contains($". Results: {expected}", notes);
        Assert.DoesNotContain("Pending", notes);
    }

    [Fact]
    public void ChangedReportOutcomes_AnsweredFailedReportHasAResultRetried_OwesNothingUntilItAnswersAgain()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        AddParticipant(cleanup, "Report", (report, Failed));
        var retried = AddParticipant(cleanup, "MeasureEval", (report, Failed)).Results.Single();
        var answered = RetentionAuditEvents.ReportOutcomes(cleanup);

        // A retry puts the result back to pending. The report is still failed, so that alone owes nothing.
        retried.Status = Pending;
        Assert.Empty(RetentionAuditEvents.ChangedReportOutcomes(cleanup, answered, Now));
        var waiting = RetentionAuditEvents.ReportOutcomes(cleanup);

        Answer(retried, Completed, 7);

        Assert.Contains("MeasureEval: Completed, 7 records",
                        Assert.Single(RetentionAuditEvents.ChangedReportOutcomes(cleanup, waiting, Now)).Notes);
    }

    [Fact]
    public void ChangedReportOutcomes_StillPending_OwesNothing()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        var answering = AddParticipant(cleanup, "Report", (report, Pending));
        AddParticipant(cleanup, "MeasureEval", (report, Pending));
        var before = RetentionAuditEvents.ReportOutcomes(cleanup);

        Answer(answering.Results.Single(), Completed, 1);

        Assert.Empty(RetentionAuditEvents.ChangedReportOutcomes(cleanup, before, Now));
    }

    [Fact]
    public void ReportOutcome_Completed_SaysWhatWasRemovedAndByWhom()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        Answer(AddParticipant(cleanup, "Validation", (report, Pending)).Results.Single(), Completed, 40);
        Answer(AddParticipant(cleanup, "MeasureEval", (report, Pending)).Results.Single(), Completed, 3);
        AddCutoffParticipant(cleanup, "Audit", Completed);

        var auditEvent = RetentionAuditEvents.ReportOutcome(cleanup, report, RetentionReportOutcome.Completed, Now);

        Assert.Equal("facility-a", auditEvent.FacilityId);
        Assert.Equal(cleanup.Id.ToString(), auditEvent.CorrelationId);
        Assert.Equal(Now.UtcDateTime, auditEvent.EventDate);
        Assert.Equal("SystemUser", auditEvent.User);
        Assert.Equal(AuditEventType.Delete, auditEvent.Action);
        Assert.Equal(RetentionAuditEvents.ReportResource, auditEvent.Resource);
        Assert.Equal(report.ReportScheduleId.ToString(), auditEvent.ResourceId);
        Assert.Equal($"Report {report.ReportScheduleId} was scrubbed by retention cleanup {cleanup.Id}: trigger " +
                     "Scheduled; mode Scrub; cutoff 2024-11-01T00:00:00Z; window 24 Months; started " +
                     "2026-11-05T02:00:00Z; completed 2026-11-05T02:03:00Z. Results: MeasureEval: Completed, 3 " +
                     "records; Validation: Completed, 40 records.",
                     auditEvent.Notes);
    }

    [Fact]
    public void ReportOutcome_Failed_NamesTheFailureAndWhoHasNotAnswered()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        AddParticipant(cleanup, "Report", (report, Pending));
        var failed = AddParticipant(cleanup, "MeasureEval", (report, Pending)).Results.Single();
        Answer(failed, Failed, 1);
        failed.ErrorMessage = "Bulk delete failed (MongoException).";

        var auditEvent = RetentionAuditEvents.ReportOutcome(cleanup, report, RetentionReportOutcome.Failed, Now);

        Assert.Equal(AuditEventType.Delete, auditEvent.Action);
        Assert.Contains($"Report {report.ReportScheduleId} could not be scrubbed by retention cleanup", auditEvent.Notes);
        Assert.Contains("; failed 2026-11-05T02:03:00Z. Results so far: MeasureEval: Failed, 1 records, Bulk " +
                        "delete failed (MongoException); Report: Pending.",
                        auditEvent.Notes);
    }

    [Fact]
    public void ReportOutcome_FailedByTwoParticipants_GivesTheTimeOfTheFirstFailure()
    {
        var cleanup = Cleanup(reportCount: 1);
        var report = cleanup.Reports.Single();
        AddParticipant(cleanup, "Report", (report, Failed));
        AddParticipant(cleanup, "MeasureEval", (report, Failed)).Results.Single().CompletedDateTime =
            Answered.AddMinutes(1);

        var auditEvent = RetentionAuditEvents.ReportOutcome(cleanup, report, RetentionReportOutcome.Failed, Now);

        Assert.Contains("; failed 2026-11-05T02:03:00Z. Results: ", auditEvent.Notes);
    }

    [Theory]
    [InlineData(RetentionReportOutcome.Completed, "was permanently deleted")]
    [InlineData(RetentionReportOutcome.Failed, "could not be permanently deleted")]
    public void ReportOutcome_Purge_SaysPermanentlyDeleted(RetentionReportOutcome outcome, string expected)
    {
        var cleanup = Cleanup(reportCount: 1, window: null);
        cleanup.InitiatedBy = RetentionInitiatedBy.SingleReport;
        cleanup.Mode = RetentionMode.Purge;
        var report = cleanup.Reports.Single();
        AddParticipant(cleanup, "Report", (report, outcome == RetentionReportOutcome.Completed ? Completed : Failed));

        var auditEvent = RetentionAuditEvents.ReportOutcome(cleanup, report, outcome, Now);

        Assert.Contains(expected, auditEvent.Notes);
        Assert.Contains("mode Purge; cutoff 2024-11-01T00:00:00Z; no window;", auditEvent.Notes);
    }

    private static RetentionCleanup Cleanup(int reportCount, int? window = 24)
    {
        var cleanup = new RetentionCleanup
        {
            Id = Guid.NewGuid(),
            RunId = Guid.NewGuid(),
            InitiatedBy = RetentionInitiatedBy.Scheduled,
            InitiatedDateTime = Started,
            InitiatedByUserId = "SystemUser",
            InitiatedByUserName = "SystemUser",
            Mode = RetentionMode.Scrub,
            CutoffDateTime = Cutoff,
            Status = RetentionCleanupStatus.InProgress
        };

        for (var i = 0; i < reportCount; i++)
        {
            cleanup.Reports.Add(new RetentionCleanupReport
            {
                Id = Guid.NewGuid(),
                RetentionCleanupId = cleanup.Id,
                ReportScheduleId = Guid.NewGuid(),
                FacilityId = "facility-a",
                RetentionWindowUnit = window is null ? null : RetentionWindowUnit.Months,
                RetentionWindowCount = window,
                CutoffDateTime = Cutoff
            });
        }

        return cleanup;
    }

    private static RetentionCleanupParticipant AddParticipant(
        RetentionCleanup cleanup,
        string serviceName,
        params (RetentionCleanupReport Report, RetentionCleanupResultStatus Status)[] results)
    {
        var participant = new RetentionCleanupParticipant
        {
            Id = Guid.NewGuid(),
            ServiceName = serviceName,
            Scope = RetentionParticipantScope.Report
        };

        foreach (var (report, status) in results)
        {
            var result = new RetentionCleanupResult
            {
                Id = Guid.NewGuid(),
                RetentionCleanupReportId = report.Id,
                RetentionCleanupReport = report,
                Status = RetentionCleanupResultStatus.Pending
            };
            if (status != Pending)
            {
                Answer(result, status, 0);
            }

            participant.Results.Add(result);
        }

        cleanup.Participants.Add(participant);
        return participant;
    }

    private static void AddCutoffParticipant(RetentionCleanup cleanup,
                                             string serviceName,
                                             RetentionCleanupResultStatus status)
    {
        var participant = new RetentionCleanupParticipant
        {
            Id = Guid.NewGuid(),
            ServiceName = serviceName,
            Scope = RetentionParticipantScope.Cutoff
        };
        participant.Results.Add(new RetentionCleanupResult { Id = Guid.NewGuid(), Status = status });
        cleanup.Participants.Add(participant);
    }

    private static void Answer(RetentionCleanupResult result, RetentionCleanupResultStatus status, long records)
    {
        result.Status = status;
        result.RecordsAffected = records;
        result.CompletedDateTime = Answered;
    }
}
