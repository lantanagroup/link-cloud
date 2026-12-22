# Retention check

Each night Report finds the reports whose clinical data has aged past the retention window, records a
retention cleanup for them, and asks the participating services to delete that data. An administrator can
also request such a run by hand. This page covers both: the settings, which reports a run selects, how it
proceeds, what a failure leaves behind, and the endpoints that request a run and read the history.

Related pages:

- [retention-schedule.md](retention-schedule.md): the Quartz job that fires the check once a day, on one
  Report instance.
- [retention-cleanup-record.md](retention-cleanup-record.md): the cleanup record the check writes, and how
  participants' replies update it.
- [retention-events.md](retention-events.md): the `RetentionCheckRequested` and `RetentionCheckComplete`
  messages.
- [retention-report-participant.md](retention-report-participant.md): how Report answers those requests
  itself, and what it deletes.
- [report-retention-dates.md](report-retention-dates.md): the dates a report ages from.

The eligibility rule is the one in
[ADR 08, Data Retention](https://keystone.lantanagroup.com/Proposals/Details/08-data-retention), Workflow
step 1.

## Settings

`RetentionCheckSettings` reads both keys once, when Report starts. The defaults are in code.

| Key                              | Default | Meaning                                                                 |
|----------------------------------|---------|-------------------------------------------------------------------------|
| `Retention:Window`               | `P3M`   | How long clinical data is kept, as one ISO-8601 years, months, weeks or days value. |
| `Retention:MaxReportsPerCleanup` | `25`    | The most reports one cleanup, and so one request message, may hold: 1 to 1000. |

`RetentionWindowParser` reads the window:

- Exactly one component: `P<n>Y`, `P<n>M`, `P<n>W` or `P<n>D`. Years become 12 months and weeks 7 days.
  Combined values such as `P1Y6M` and time values such as `PT24H` are rejected.
- At most 36 months or 1095 days after conversion, so `P3Y` and `P156W` are the largest accepted.
- The result is the contract's `RetentionWindow { Unit, Count }`, in months or days. Months stay calendar
  months. Never read the value with `XmlConvert.ToTimeSpan` or `TimeSpan`: both turn `P3M` into a flat
  90 days.

The cap is limited to 1000 because a cleanup is one Kafka message. A report adds at most about 350 bytes,
so 1000 keeps a request near 350 KB, under Kafka's default 1 MB message size. A request the broker rejects
would leave its reports claimed and unsent.

An invalid value never falls back to the default, because retention deletes data. Report still starts:
`RetentionScheduleHostedService` logs the errors at `Error`, and every firing logs an error and does nothing
until the configuration is fixed. With valid settings, startup logs one line such as "Retention checks will
use a window of P3M (3 Months) and at most 25 reports per cleanup."

## Which reports are eligible

A report is eligible when its retention status is `None` and its governing date is strictly before the
cutoff. `RetentionEligibilityQuery` applies that rule:

- The governing date is `CompletedDate` for a report that finished, even if it was soft-deleted later, and
  otherwise `SoftDeletedDate`. Only a report that never finished gets a `SoftDeletedDate`, so the query
  compares `CompletedDate ?? SoftDeletedDate`.
- A report with neither date never finished and was never deleted. It has no clock and is never selected.
- Soft-deleted reports are included. The query deliberately has no `IsDeleted` filter, unlike the other
  report queries.
- A report already in a cleanup is `PendingDeletion` or `Scrubbed`, so it is never selected again. That
  covers reports in an in-progress, partial or failed cleanup.
- A report exactly on the cutoff is not selected.
- Results come oldest first, then by id, up to the cap.

The query only reads. A report it returns can still be taken by another cleanup first; the cleanup manager
claims a batch's reports atomically, in one `UPDATE`, and skips those already taken.

## The cutoff

`RetentionCutoff.From(now, window)` counts the window back from the moment the check runs:

- `now` comes from `TimeProvider`, not from the firing's scheduled time, which after an outage or a
  recovery is an earlier firing's time rather than the moment the check runs.
- It is converted to UTC first, so the offset it arrives with does not matter.
- Months are calendar months. When the day does not exist in the earlier month, the cutoff is that month's
  last day: three months before 31 May is 28 February, or 29 February in a leap year.
- The time of day is kept, so the cutoff is exactly one window before the run.

The cutoff is computed once per run. Every report in the run carries that window and cutoff, and the
request's top-level `CutoffDateTime` is the same value. Re-sends and retries reuse them; they are never
recomputed.

## A run

`RetentionCheck` is the job's `IRetentionCheckWorker`. Each run:

1. Stops with an error log if the settings are invalid.
2. Re-sends unanswered requests through `IRetentionPendingResender`. The registered `NoRetentionResends`
   only logs at `Debug`, because re-sending is not built yet; replace that registration when it is.
   Re-sends come first so an unanswered request does not wait behind a large new backlog. New reports do
   not depend on them, so a re-send failure is logged at `Error` and the run carries on.
3. Computes the cutoff and the run id.
4. Hands the run to `RetentionCleanupRequester`, which loops until no eligible report is left, checking for
   cancellation on each pass:
   1. selects up to `Retention:MaxReportsPerCleanup` eligible reports;
   2. records a cleanup for them with `IRetentionCleanupManager.CreateAsync`, which moves each report it
      takes from `None` to `PendingDeletion`;
   3. publishes the request it returns;
   4. records that the request was sent with `RecordSentAsync`.
5. Logs one `Information` summary: the cutoff, the window, cleanups requested, reports included, and
   reports skipped because another cleanup took them first.

Each pass takes the reports it selects out of `None`, so the next query moves on to the following reports
without any paging. A backlog larger than the cap becomes several cleanups in one run, one after another.

Every scheduled request carries `InitiatedBy = Scheduled`, `Mode = Scrub` and no `Participants` list, which
means every expected participant. The cleanup record stores `SystemUser` as the initiator; the initiator is
never sent on Kafka.

Manual runs use the same `RetentionCleanupRequester`; see [Manual runs](#manual-runs).

The run is traced as a `RetentionCheck.Run` span, with the run id, cutoff and counts as tags, inside the
job's own span.

## The run id

`RetentionRunIds.For(scheduledFireTime)` is a version 5 name-based UUID of
`retention-check|<fire time in UTC>`, built with the shared `NameBasedGuid`. A run recovered on another
instance gets the original firing's time from the job (see
[retention-schedule.md](retention-schedule.md), *Fire time*), so its cleanups share the crashed run's id and
group with them in the cleanup history.

The id only groups cleanups. It is predictable, because its namespace is in this repository, so it must never
decide access. Nothing about a cleanup's safety depends on it.

## When a run stops early

| What happens | What the run does | What is left behind |
|---|---|---|
| The settings are invalid | Logs an error and does nothing. | Nothing. |
| `Retention:Participants` is invalid | The manager records the cleanup `Failed` with the reason and sends nothing; the run logs a warning and stops, since every further batch would fail the same way. | One `Failed` cleanup; its reports stay `None` and are selected again once the list is fixed. |
| A report is selected a second time in one run | Logs an error and stops. This should never happen; it guards against looping forever. | Whatever the run had finished. |
| Publishing fails | Logs an error naming the cleanup and rethrows; the job logs the failure and waits for the next firing. | The cleanup is recorded with no send time, and its reports are `PendingDeletion`, so no later run selects them. Re-sending is not built yet, so until it is, nothing sends that cleanup and its reports keep their data past the window. Nothing is deleted early. |
| Recording the send fails after a successful publish | The exception reaches the job. | The participants have the request, but it is recorded as unsent. Once re-sending exists it asks again, and participants answer a repeated request harmlessly. |
| The run is canceled | Stops at the next step that observes the cancellation: between batches, or inside one, because every call takes the job's token. | Every earlier cleanup is recorded and sent. A cancellation inside a batch can leave its cleanup recorded but unpublished, or published but recorded as unsent; either way it is left as after a failed publish or a failed send record. |

## Replays, recovery and concurrency

Only one retention run happens at a time across all Report instances: the job is
`[DisallowConcurrentExecution]` in a clustered Quartz store (see [retention-schedule.md](retention-schedule.md)).

A replayed or recovered firing cannot clean a report twice. The cleanup manager takes a report only while
it is `None`, in a single `UPDATE`, so a report already in a cleanup is skipped. A run that crashed after
recording a cleanup but before publishing it leaves that cleanup unsent rather than lost, and the recovery
does not select its reports again. It stays unsent until re-sending is built.

A manual run creates its cleanups through the same `CreateAsync`, so if one runs at the same time as the
scheduled check, whichever claims a report first takes it and the other skips it. Single-report cleanups are
not built yet. When they are, they must use `CreateAsync` too.

## Manual runs

`POST /api/report/retention-runs` starts a run for an administrator. `ManualRetentionRun` carries it out inside the
request. Each batch is one query, one transaction and one Kafka message, so the request does not wait for the
services to delete anything. It differs from a scheduled run in these ways:

- The window comes from the request, with the rules of `RetentionWindowParser`. Without one, the configured
  `Retention:Window` is used. A window shorter than the configured one is allowed.
- The run id is random. `RetentionRunIds.For` is only for scheduled runs.
- `InitiatedBy` is `Manual`. The cleanup record stores the `sub` claim as the user id. The user name is the
  token's `name`, then its given and family names, then its email. A token with no user, as with anonymous
  access, is recorded as `Unknown`.
- It does not re-send unanswered requests.
- It does not select reports from a failed or partial cleanup, because those are `PendingDeletion`.

| Outcome | Response |
|---|---|
| At least one cleanup was requested | `201`, with the run's address in `Location`, its cutoff and its counts. |
| No report was eligible | `200` with zero counts and a null `runId`. Nothing is recorded. |
| The window is invalid | `400`. |
| Another run is in progress | `409`. `activeRunId` and `activeRunStartedDateTime` name it, and are left out when it has not recorded a cleanup yet. |
| The retention settings are invalid | `500` with the errors. Nothing is recorded. |
| `Retention:Participants` is invalid | `500` with the errors. The run is in the history as `Failed`. |
| Publishing fails | `500`. What is left behind is the same as for a scheduled run. See *One run at a time* for what it blocks. |

### One run at a time

A manual run is refused while any `Scheduled` or `Manual` cleanup has a `Pending` result from a service in
`Retention:Participants`. The cleanup's status does not decide this: it becomes `Failed` or `Partial` at the
first failure, while other services still work. So one service that never replies blocks every later manual
run. That is deliberate, because it makes someone look at the stuck cleanup. It also means that every service
in `Retention:Participants` must answer `RetentionCheckRequested`; a listed service that has no consumer
blocks manual runs for good.

A cleanup keeps the participants it was created with. Results from a service that has since left the list do not
block a run, because nothing expects that service to answer. If the service is added back, they block again until
it answers those cleanups or someone closes them. While the list itself is invalid, every pending result counts.

A cleanup that was recorded but never published counts too, whether a scheduled or a manual run left it. No
service has its request, so nobody will reply, and every manual run is refused until re-sending is built or
someone repairs the cleanup by hand. It is not undone automatically, because Kafka can report a failure for a
message it did deliver.

`RetentionRunLock` makes the check and the run exclusive across Report instances. It is a SQL Server
application lock, held for the whole run by a transaction on a connection of its own. A second request waits
up to five seconds for it, and is then refused.

The scheduled check takes no lock and is never refused.

### Cancellation

The request's token stops a manual run only between batches. Inside a batch, only Report shutting down does.
Otherwise a closed browser could leave a cleanup recorded but never sent, which nothing re-sends yet and which
blocks every later manual run.

## Reading the history

| Endpoint | Returns |
|---|---|
| `GET /api/report/retention-runs` | A page of runs, newest first, scheduled ones included. |
| `GET /api/report/retention-runs/{runId}` | One run, its cleanups, and each service's counts and failures. |
| `GET /api/report/retention-settings` | The configured window and the longest one allowed. |

A run is not stored on its own. `RetentionRunQuery` builds it from the cleanups that share a run id:

- `status` applies `RetentionCleanupRules.CalculateStatus` to all of the run's results. A cleanup with no
  results was recorded `Failed` without a request, and counts as a failure.
- `isActive` is true while a result from a service in `Retention:Participants` is `Pending`, the same rule that
  refuses a manual run. A run can be `Partial` and active at the same time. It can also be `InProgress` and not
  active, when the only services left to reply are no longer in the list. Each cleanup and each service in the
  detail has its own `isActive`, by the same rule.
- `completedDateTime` is set only when every cleanup completed.
- Windows are returned in months or days, as they are stored, so `P1Y` comes back as `P12M`.
- The user's name is returned, but not the user id.

The Admin UI reaches these endpoints through the Admin BFF's `api/report` route.

### The Retention Cleanup screen

The Admin UI shows the history at `/retention-cleanup` and one run at `/retention-cleanup/{runId}`, under
System in the menu. The code is in `Web/Admin.UI/src/app/components/retention-cleanup`.

- A row is a run. The detail groups the services by cleanup when the run has more than one.
- A run without a `completedDateTime` shows "In progress" while `isActive` is true, and "Not completed" after
  that. A `Partial` or `Failed` run that is still active also says "still running" next to its status.
- An `InProgress` status that is not active shows "Not finished", because the services left to reply are no longer
  in the list. The detail marks them with "no longer expected to reply". The screen takes this from `isActive` on
  the run, the cleanup and the service, and never works it out from the pending counts.
- A service with the `Cutoff` scope replies once for the whole cleanup, so its counts are not report counts.
  The table says so under its name.
- Only a single-report run has no window. It shows "Not applicable".
- A cleanup that asked no service shows its `failureReason` in place of the services.
- "Request Retention Cleanup" opens a dialog that starts at the configured window. It says that the deletion is
  permanent and covers every facility, and warns again when the window is shorter than the configured one. The API
  has no such guard: it accepts any window within the limits.
- When a request fails with a server error or gets no answer, the dialog says that a run may have started anyway,
  because a cleanup is recorded before it is published.
- The screen does not poll. Refresh asks for the same page again.
- The API's `IsLinkAdmin` policy decides who can read the history. The Admin UI sends a 403 to
  `/unauthorized`, but shows the menu entry to everyone.

## Publishing

`RetentionCheckRequestedProducer` publishes on `RetentionCheckRequested`, keyed by the `RetentionCleanupId`
with the same value in the `X-Correlation-Id` header. It waits for the broker to acknowledge each message and
throws on a failed delivery, so a request is never recorded as sent unless Kafka has it. The producer is
created the first time it is needed, from the `KafkaConnection` Report already registers. It asks for the
client id `Report_RetentionCheckRequested`, but the shared `KafkaProducerFactory` replaces every producer's
client id with `KafkaConnection`'s, so it runs under that one, like Report's other producers.
`AddRetentionSchedule` registers the producer, the publisher, the worker and the re-send placeholder.

## Tests

| Test class | Covers |
|---|---|
| `UnitTests.Report.RetentionWindowParserTests` | Every unit, the limits, malformed values. |
| `UnitTests.Report.RetentionCheckSettingsTests` | Defaults, invalid values, both keys invalid together. |
| `UnitTests.Report.RetentionCutoffTests` | Month ends, leap days, day counts, offsets. |
| `UnitTests.Report.RetentionRunIdsTests` | Same firing gives the same id; a pinned id. |
| `UnitTests.Shared.NameBasedGuidTests` | Values from an independent version 5 implementation. |
| `UnitTests.Report.RetentionCheckTests` | Call order, the request's fields, batching, every early stop, cancellation. |
| `UnitTests.Report.RetentionCleanupRequesterTests` | A manual run's cleanups, and a caller that goes away inside a batch. |
| `UnitTests.Report.ManualRetentionRunTests` | Refusals, the window and cutoff used, each outcome, the lock's release. |
| `UnitTests.Report.RetentionRunControllerTests`, `RetentionRunControllerHttpTests` | Each response, the recorded user, input limits, the JSON. |
| `UnitTests.Report.RetentionCheckRequestedProducerTests` | Topic, key, header, delivery failures. |
| `IntegrationTests.Report.Managers.RetentionEligibilityQueryTests` | The eligibility rule on SQL Server. |
| `IntegrationTests.Report.RetentionCheckTests` | Whole runs on SQL Server: batching, replay and recovery, a failed publish, invalid participants, and the next run after participants complete or fail a cleanup. |
| `IntegrationTests.Report.ManualRetentionRunTests` | Manual runs on SQL Server: what is recorded, refusals, several requests at once, the history. |
| `Web/Admin.UI/e2e/mocked/retention-cleanup.spec.ts` | The screen against a mocked API: each status, paging, errors, a run with several cleanups, a user without the permission. |

The integration tests share one database with the rest of the collection, and a run reads every facility, so
each test works in its own year long before any real data and asserts only on its own reports.
