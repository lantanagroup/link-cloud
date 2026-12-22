# Retention audit trail

Report writes the audit trail of every retention cleanup from its own cleanup record. The participants write
nothing. The events are ordinary `AuditEventMessage`s on `AuditableEventOccurred`, sent through the shared
audit publisher and stored by the Audit service like any other. The cleanup record is in
[retention-cleanup-record.md](retention-cleanup-record.md); the design is the *Audit events* section of the
approved [LEGLINK-1242 contract](https://lantana.atlassian.net/wiki/spaces/LSD/pages/2339635201), built under
LEGLINK-1218.

## The events

There are two kinds. `RetentionAuditEvents` builds both.

| | Cleanup requested | Report outcome |
|---|---|---|
| Written when | The cleanup is recorded and will be requested. | A report's outcome is first known, again each time it changes, and again when a failed report's last participant has answered. |
| How many | One per cleanup. | One per report, per outcome, plus one for a report that failed while participants were still pending. |
| `Action` | `Create` | `Delete`, for a failure as well as a success. |
| `Resource` | `RetentionCleanup` | `Report` |
| `ResourceId` | The `RetentionCleanupId`. | The report's `ReportSchedule.Id`. |
| `FacilityId` | None. A cleanup can cover several facilities. | The report's facility. |
| `UserId`, `User` | Who started the cleanup: `SystemUser` for a scheduled run, otherwise the person. | The same, so the deletion reads as done on their instruction. |
| `Notes` | Trigger, mode, cutoff, window and the number of reports. | Trigger, mode, cutoff, window, when the cleanup started and the outcome was reached, and every report-scoped participant's result. |

Both kinds carry the `RetentionCleanupId` as `CorrelationId`, so a cleanup's request and its reports' outcomes
can be read together on the audit screen. `ServiceName` is `Report`, and `EventDate` is when the event was
built.

The notes are one sentence, because the audit screen shows them as one paragraph:

```text
Retention cleanup 6d0f... requested: trigger Scheduled; mode Scrub; cutoff 2024-11-01T00:00:00Z; window 24
Months; 25 reports.

Report 91c2... was scrubbed by retention cleanup 6d0f...: trigger Scheduled; mode Scrub; cutoff
2024-11-01T00:00:00Z; window 24 Months; started 2026-11-05T02:00:00Z; completed 2026-11-05T02:03:00Z. Results:
MeasureEval: Completed, 3 records; Report: Completed, 5 records; Validation: Completed, 40 records.

Report 77ab... could not be scrubbed by retention cleanup 6d0f...: ...; failed 2026-11-05T02:02:00Z. Results so
far: MeasureEval: Failed, 0 records, Bulk delete failed (MongoException); Report: Completed, 5 records;
Validation: Pending.

Report 77ab... could not be scrubbed by retention cleanup 6d0f...: ...; failed 2026-11-05T02:02:00Z. Results:
MeasureEval: Failed, 0 records, Bulk delete failed (MongoException); Report: Completed, 5 records; Validation:
Completed, 40 records.
```

- While a participant is still pending the results read `Results so far`. Once every participant has
  answered they read `Results`.
- The time is when the outcome was reached: the last completion for a success, the first failure for a
  failure.
- The results list the cleanup's report-scoped participants, which by default are Report, MeasureEval and
  Validation. A service that is not a participant, as DataAcquisition is not yet, does not appear.
- A run an administrator starts (LEGLINK-1247) records its cleanups the same way, so each gets a request
  event with trigger `Manual` and that person as the user. A run that is refused, or finds nothing eligible,
  records no cleanup and so writes no event.
- A single-report cleanup has no window, so its notes say `no window` and name the report.
- A cleanup whose reports were selected by different windows lists each window once.
- A purge reads `was permanently deleted` or `could not be permanently deleted`.
- The events hold identifiers, counts and the participants' error messages, which the contract keeps free of
  stack traces and PHI. They never hold clinical data.

## When a report's outcome is known

`RetentionCleanupRules.CalculateReportOutcome` decides it from the results of the report-scoped participants
for that report, the same results that decide `Scrubbed`:

| Results for the report | Outcome |
|---|---|
| At least one `Failed` | Failed, without waiting for the participants still pending. |
| Every one `Completed` | Completed. This is also when the report becomes `Scrubbed`. |
| Anything else | Not known yet. No event. |

`RetentionCleanupManager.ApplyCompletionAsync` takes where each report stands before it applies a reply and
again afterwards: its outcome, and whether every report-scoped participant has answered for it
(`RetentionReportStanding`). It writes an event for every report whose outcome is now known and differs, and
for every report whose last participant has just answered. So:

- A report that fails gets its failure event on the first failure. The event shows the other participants as
  they stand, which can be `Pending`, under `Results so far`.
- The other participants still do their part after that, and a participant that completes has deleted the
  report's data. Their replies do not change the outcome, so the replies in between add no event, but the
  one that leaves nothing pending writes the failure event again with every participant's result. Without
  it the trail would show a participant as `Pending` that had in fact deleted data.
- A report whose failure is also its last answer gets one event, already complete.
- A report that failed and is later completed gets another event, with the same `CorrelationId` and
  `ResourceId`, which is how a reader tells it replaces the earlier ones.
- A duplicate or stale reply changes nothing and writes nothing.

## What gets no event

- **A cleanup recorded `Failed` because `Retention:Participants` is invalid.** No request was made, and the
  same reports produce another failed cleanup on every run until the list is fixed.
- **A run that finds nothing eligible, or whose reports another cleanup already took.** No cleanup is
  recorded.
- **Report's automatic re-send of an unanswered request.** Only a person retrying a cleanup is audited; see
  *What LEGLINK-1217 adds*.
- **A cutoff-scoped participant's result.** It belongs to no report, so no report event carries it. The
  default participants are all report-scoped.
- **A report one participant never answers for, when none has failed it.** It has no outcome until
  LEGLINK-1217 lets Report stop waiting. When another participant has failed it, the report has its failure
  event but not the one with every result, for the same reason.

One run over `Retention:MaxReportsPerCleanup` reports is several cleanups, so it writes several request
events.

## A request event does not mean the request was sent

The request event is written when the cleanup is **recorded**, which is before the scheduled check publishes
`RetentionCheckRequested`. If that publish fails, the cleanup stays `InProgress` with a `SendCount` of 0 on
every result, its reports stay `PendingDeletion`, and the trail still holds the request event. The event is
true to what Report did, which is take the reports, but no participant has been asked. `SendCount` on the
cleanup record is what says whether the request left; getting such a cleanup moving again is LEGLINK-1217.

## How the events are sent

`RetentionAuditTrail` publishes them through the shared `IAuditPublisher`, one at a time, **after** the
transaction that recorded the change has committed. The manager builds the events inside the transaction,
from the rows it wrote, and hands them over afterwards, so an attempt that is rolled back or replayed leaves
no event behind.

This is the same publisher every audited REST endpoint uses, with the same limit: **an event can be lost**.
The publisher retries, then counts the event on `audit_publish_failed` and logs it whole. A Report that stops
between the commit and the publish loses the event too, because the redelivered reply changes nothing and so
owes nothing. See [auditing-known-limits.md](auditing-known-limits.md).

Report's cleanup record still holds who started the cleanup, the mode, the cutoff, and each participant's
latest result, count and error for each report. It is not a history. A later reply replaces a result, so the
record cannot give back a lost event about a failure that a participant has since completed.

The events go out one at a time, and the publisher waits up to `AuditPublishOptions.ResponseTimeout` (3 seconds
by default) for each. The reply that settles every report in a cleanup therefore holds its Kafka consumer
for up to `Retention:MaxReportsPerCleanup` times that when the broker is not confirming: 75 seconds at the
default cap of 25. Keep that product well under the consumer's poll interval when raising the cap.

The transactional outbox (LEGLINK-1731) closes the gap for every sender at once by replacing the publisher.
When it lands, the two `WriteAsync` calls in `RetentionCleanupManager` move inside their transactions, which
is where an outbox publisher has to be called.

Report registers the shared auditing with `AddLinkAuditing<ReportDbContext>()` and attaches the property-change
interceptor to its context, as every service with a context does. No Report endpoint is marked auditable yet,
and the interceptor only captures changes saved inside an audited request, so today it records nothing. The
retention events are built by hand and do not use it.

## What LEGLINK-1217 adds

Retry and recovery are not built, so two events have nowhere to be written from yet:

- **An administrator's retry** gets a request-time event of its own that names the person who retried, not
  the cleanup's original initiator. The code that performs the retry has to write it.
- **Report giving up on an unanswered participant** marks a result `Failed` outside the reply path. That code
  has to take `RetentionAuditEvents.ReportOutcomes` before the change and write
  `RetentionAuditEvents.ChangedReportOutcomes` after it commits, as `ApplyCompletionAsync` does.

A retried result goes back to `Pending`, so the report is waiting for an answer again, and the reply that
leaves nothing pending writes a new event without anything else being added.

## Tests

| Test | What it covers |
|---|---|
| `UnitTests.Report.RetentionAuditEventsTests` | Both events' fields and notes, single-report and purge wording, and which reports are owed an event after a change. |
| `UnitTests.Report.RetentionCleanupRulesTests` | The outcome table. |
| `UnitTests.Report.RetentionAuditTrailTests` | The service name, the order, a publisher that fails outright, and the registration `Program.cs` uses. |
| `IntegrationTests.Report.Managers.RetentionCleanupManagerTests` | On SQL Server: the request event, no event for a failed or empty cleanup, and the report events for a success, a first failure, a late success, a duplicate and a cutoff-scoped reply. |
| `IntegrationTests.Report.RetentionCheckTests` | Whole scheduled runs: one request event per cleanup, and the report events once participants reply. |
