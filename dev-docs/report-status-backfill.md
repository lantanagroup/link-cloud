# Report status backfill

Report keeps two generations of status. The old ones (`ReportSchedule.Status`,
`ReportEntry.ReportingStatus`, `ReportEntry.SubmissionStatus`) are written by the service's own
listeners. The new ones (`ReportSchedule.ReportStatus`, `ReportEntry.PatientReportingStatus`,
`ReportEntry.ValidationPassed`) are written from `ReportStatusUpdated` events, described in
[report-status-events.md](report-status-events.md). Rows created before those events were tracked
have the new columns blank.

Migration `20261230191200_BackfillReportLifecycleStatus` fills them from the old statuses. The
ticket is [LEGLINK-1224](https://lantana.atlassian.net/browse/LEGLINK-1224), which also holds the
mapping as it was proposed and discussed.

## What it changes

- Only blank values are filled. A value a status event already wrote is left alone, with one
  exception: the `Canceled` rule below.
- The old status columns are read and never changed, so rolling back needs no reverse mapping. The
  migration's `Down` does nothing.
- It is safe to run twice, and safe to restart after it stopped part way.

## Report status

| Old `Status`                    | New `ReportStatus`      |
|---------------------------------|-------------------------|
| `New`, `Scheduled`, `EndOfPeriod` | `Pending`               |
| `Submitted`                     | `Completed`             |
| `CompletedNotSubmitted`         | `CompletedNotSubmitted` |

Nothing maps to `Failure`; the old model has no equivalent. A value the migration does not know
becomes `Pending`.

### Canceled

A report deleted while it was in progress is an aborted report, and gets `Canceled`. The migration
writes it when all of these hold:

- the report is soft-deleted,
- its new status is `Pending`,
- its end-of-period job has run,
- its old status is `New` or `EndOfPeriod`.

This rule also applies to reports created after status tracking began, so that every aborted report
reads the same.

`Canceled` cannot be undone, which is why the old status has to agree. A deleted report can read
`Pending` without having been in progress: `ReportScheduleStatusRollup` skips deleted reports, so a
report that finished and was deleted before its status was recalculated stays `Pending`. `New` and
`EndOfPeriod` are the two old statuses the old restore rule (`ScheduleStatusExtensions.CanRestore`)
refuses as deleted mid flight.

Every other soft-deleted report keeps the mapped value: its finished status, or `Pending` when it
was deleted before its period ended.

## Patient status

The status comes from the pair of old columns.

| Old `ReportingStatus`                    | Old `SubmissionStatus` | New `PatientReportingStatus` | Final? |
|------------------------------------------|------------------------|------------------------------|--------|
| `PassedValidation` or `FailedValidation` | `Submitted`            | `Submitted`                  | Yes    |
| `PassedValidation` or `FailedValidation` | `NotSubmitted`         | `NotSubmitted`               | Yes    |
| `NotReportable`                          | `NotEligable`          | `NotReportable`              | Yes    |
| `PassedValidation` or `FailedValidation` | `Submitting`           | `Submission`                 | No     |
| `PendingValidation`                      | `PendingValidation`    | `Validation`                 | No     |
| `PatientIdentified`                      | blank                  | `PatientIdentified`          | No     |
| `PassedValidation` or `FailedValidation` | any other value        | `Validation`                 | No     |
| any other pair                           |                        | `PatientIdentified`          | No     |

The first six rows are every pair the service writes. The last two are a safety net, so no patient
is left blank.

An unclear pair always gets a status that is still in progress. `ReportStatusManager` lets the
patient's next status event correct an in-progress status, and never changes a final one.

`FailedValidation` does not become `Failed`: those patients are still submitted. The result is kept
in `ValidationPassed`.

## Validation result

| Old `ReportingStatus` | New `ValidationPassed` |
|-----------------------|------------------------|
| `PassedValidation`    | true                   |
| `FailedValidation`    | false                  |
| anything else         | blank                  |

The result has its own blank. A patient validated before status tracking began can already have a
status from a later event, and still gets its result filled. A result that a validation event
recorded (`ValidationResultUpdatedOn` is set) is never replaced.

`ValidationMessageCount` and `ValidationResultUpdatedOn` stay blank: the old model has no message
count, and a blank date lets a validation event that arrives later win.

## How it runs

`ReportSchedule` is small and is updated in the migration's transaction.

`ReportEntry` has one row per patient per report. It is walked in primary key order, 2,000 rows at a
time, outside the migration's transaction, so each batch commits on its own and no batch locks the
whole table. Migrations run with a 30 minute command timeout (`EFMigrations`).

Every statement runs through `EXEC`, like the backfill in
[report-retention-dates.md](report-retention-dates.md): the generated idempotent script adds the
new columns earlier in the same batch, and SQL Server rejects a batch that names a column which does
not exist yet.

## Checks to run in an environment first

```sql
-- Every status pair that exists; a pair outside the first six rows of the patient table falls
-- into the safety net
SELECT ReportingStatus, SubmissionStatus, COUNT(*) AS Patients
FROM ReportEntry
GROUP BY ReportingStatus, SubmissionStatus;

-- Unfinished patients under finished reports; should be zero.
-- A blank SubmissionStatus is tested on its own: without that, NOT (...) is unknown for a
-- validated or not-reportable patient with no submission status, and the row is left out.
SELECT s.Status, COUNT(*) AS Patients
FROM ReportEntry e
JOIN ReportSchedule s ON s.Id = e.ReportScheduleId
WHERE s.Status IN ('Submitted', 'CompletedNotSubmitted')
  AND (e.SubmissionStatus IS NULL
       OR NOT (e.ReportingStatus IN ('NotReportable', 'PassedValidation', 'FailedValidation')
               AND e.SubmissionStatus IN ('Submitted', 'NotEligable', 'NotSubmitted')))
GROUP BY s.Status;
```

## What it does not do

- It does not mark a patient `Failed`. A patient that was already stuck stays `PatientIdentified`.
- It does not ask for a report's status to be recalculated. A report that is `Pending` stays
  `Pending` until something requests a recalculation, such as one of its patients reaching a final
  status.

## Tests

`ReportStatusBackfillMigrationTests` runs on real SQL Server. It rolls back to the previous
migration, seeds one row per case above (blank and already tracked), applies the migration and
checks every value. It also runs the migration a second time, and over more rows than one batch.
