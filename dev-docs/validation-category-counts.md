# Stored validation category counts

The validation service stores each report's count of findings per category as it validates the
report's patients. The pre-qualification screen can read those counts instead of downloading every
finding and counting them on each load, and the counts are kept after the report's findings are
deleted by retention. This page covers what is counted, how the counts are written and read, and
what retention has to do with them. The ticket is
[LEGLINK-1313](https://lantana.atlassian.net/browse/LEGLINK-1313), the Dev sub-task of
[LEGLINK-1312](https://lantana.atlassian.net/browse/LEGLINK-1312). The screen change is
[LEGLINK-1017](https://lantana.atlassian.net/browse/LEGLINK-1017), and the findings cleanup is
[LEGLINK-1215](https://lantana.atlassian.net/browse/LEGLINK-1215).

## The three tables

| Table | One row per | Kept |
| --- | --- | --- |
| `report_category_count` | report and category: `issues`, plus the category's `title`, `acceptable` and `submit` as they were when the count was last written | as long as the report |
| `patient_category_count` | report, patient and category: `issues` | until the report's findings are deleted |
| `report_category_count_status` | report: `last_updated` | as long as the report |

The report totals are what the endpoints read: about 50 rows per report, one per category that has
findings. The per-patient rows exist only so that a patient validated again replaces its earlier
counts instead of adding to them (see *Writing*). The status row does two jobs. Its presence means
the report's counts were written, which is how a report with no findings (status row, no totals)
differs from one validated before counts existed (no status row). It is also the row that is
locked while a patient's counts are applied.

There is no foreign key to `category`. A count must survive its category being deleted, which is
also why the title and flags are copied onto the total rather than joined.

The tables come from `V20261021__Add_category_counts.sql` in deployed environments, where every
statement is guarded because the pipeline re-applies every script on each deploy. The docker
profile creates them through Hibernate (`ddl-auto: update`).

Like the rest of validation's schema, the id columns are `varchar`. The SQL Server JDBC driver
sends string parameters as `nvarchar` by default. Compared with a `varchar` column under the SQL
collation, that makes SQL Server convert the column (`CONVERT_IMPLICIT`) and scan the whole index
instead of seeking. It made validation's `result` queries scan: one patient's findings read about
2,000 pages locally instead of 4. For these tables it would be worse, because the locked status
lookup would range-lock every report's row, so one report's counts would block all the others.

So validation's `application.yml` sets the driver's `sendStringParametersAsUnicode=false`, through
`spring.datasource.hikari.data-source-properties`. String parameters are then sent as `varchar` and
match the columns, and every lookup and the lock seek on their unique index. App Configuration
defines only the datasource URL and credentials for validation, so the setting applies in every
environment without provisioning. `DataSourceSettingsTest` fails if it is removed. A future
`nvarchar` column must be mapped with `@Nationalized`, so its parameters are still sent as
`nvarchar` and its non-Latin characters survive.

A local database built from an earlier version of this branch may have these columns as
`nvarchar`. That still seeks, so it needs no action; `ddl-auto: update` leaves existing column
types alone, so drop the three tables if you want the local schema to match.

## What is counted

`CategoryCountService.recordPatientCounts` counts one patient's findings, after categorization:

- A finding with categories is counted once in each of them, **whatever the category's `submit`
  flag**. Category ids are compared case-insensitively, as the database collation compares them,
  so two spellings of one id are one category.
- A finding with no category is counted under `uncategorized`, which has `submit = true`
  (`Category.UNCATEGORIZED`).

This is not the same set as the saved findings. `ReadyForValidationConsumer` saves only findings
with at least one `submit = true` category
([LEGLINK-653](https://lantana.atlassian.net/browse/LEGLINK-653)), so findings with no category, or
with only non-submitted categories, are counted but never saved. A drill-down into such a category
finds no findings to list.

### Rubric checks in place of categories

When the VaaS bridge is on, the rubric engine validates the patient and its checks stand in for
categories. `CategoryCountService.recordPatientCheckCounts` writes them to the same tables, with the
same replace-per-patient logic and lock:

- The findings counted are the ones the pre-qualification OperationOutcome reports
  (`ReportedRubricFindings.isReported`): a check id, and ERROR or WARNING as the check emitted it.
  INFORMATION findings, including those a check could not evaluate, are not counted.
- `category_id` and `title` are the check id. Checks have no title, and the failure message is too
  long for the 255-character `title`.
- `acceptable` is true when the check's severity is WARNING, so the screen's two tables split the
  checks the way the bridge judges pass and fail. `submit` is always true.
- `guidance` holds the check's `failureMessage`. It is the only column a legacy category leaves
  null: its guidance is read from the category when the counts are served.

The checks come from the exact rubric version that ran. If they can't be loaded, the counts are
still written, titled with the check id, without guidance.

A report validated partly with the bridge off and partly with it on holds both legacy categories
and check ids.

The counts are fixed when each patient is validated. A later change to a category's rules, title
or flags does not move them. The screen's old live view, which re-categorized every finding with
the current rules on each load, did move.

## Writing a patient's counts

`ReadyForValidationConsumer.validate()` calls `recordPatientCounts` with every finding, saved or
not, and then `ResultService.replacePatientResults` with the submitted ones. The bridge path calls
`recordPatientCheckCounts` and then `replacePatientResults` with every finding. Only a counted
finding is saved with its `check_id`, so a finding that has one is exactly one its check's count
counted, even when the category override moved its severity. Both replace the
patient's earlier rows instead of adding to them: `replacePatientResults` deletes the patient's
saved findings and their category links, then saves the new list, in one transaction. It runs
even when the list is empty, so a patient validated again with no submitted findings keeps none.
A retry of either step therefore leaves one set of counts and one set of findings, which keeps the
stored counts and the drill-down in agreement. Validation runs one patient at a time and nothing
in validation marks a report as finished, so a report's totals fill in patient by patient and are
complete once its last patient has been validated. Whether that has happened is answered by the
BFF's `inProgress` flag (see *Reading*), not by validation.

A patient can be validated more than once for the same report: a Kafka redelivery, or the
`MeasureReportGenerated` null-key race sending `ReadyForValidation` twice. Adding each patient's
counts to the totals would count it twice. So each write replaces the patient's previous
contribution:

1. Create the report's status row if it doesn't exist, **in a transaction of its own**. Two
   patients of a new report can race to create it, and the loser's insert fails on the unique
   constraint. Catching that failure inside the counting transaction would leave that transaction
   marked rollback-only.
2. In a second transaction, lock the status row (`PESSIMISTIC_WRITE`; on SQL Server, `updlock,
   holdlock, rowlock`). Every patient of a report waits on the same row, so one report's totals are
   updated one patient at a time while other reports run in parallel. The totals can then be read
   and written through JPA without lost updates.
3. For each category the patient has now or had before, update the patient's row to the new count
   and add the difference to the report total. A row whose count reaches 0 is deleted.
4. Set the status row's `last_updated`.

Rows are updated in place, not deleted and re-inserted, because Hibernate flushes inserts before
deletes and a re-insert would hit the unique constraint before the delete ran.

A per-report count of patients was considered and dropped. A patient with no findings writes no
per-patient rows, so a repeat of that patient can't be detected and would be counted twice.

## Reading the counts

**Validation:**
`GET /api/validation/facilities/{facilityId}/reports/{reportId}/category-counts?submit=`

- `200`: `{ facilityId, reportId, lastUpdated, categories: [{ categoryId, title, acceptable, submit,
  issues }] }`, most issues first, then by category id. `lastUpdated` is ISO-8601.
- `submit=true` or `submit=false` returns only the categories with that flag; without it, all of
  them. `submit=true` gives the submitted categories plus `uncategorized`.
- `200` with an empty list: the counts were written but no category matches, including a report
  whose patients had no findings.
- `404` Problem: the report has no stored counts.

**Admin BFF:**
`GET /api/aggregate/reports/{reportScheduleId}/validation-category-counts?submit=`

The BFF looks up the report schedule's facility in Report, calls the validation endpoint, and adds
each category's current `guidance` and `severity` from validation's category list, matched by id
case-insensitively. A rubric check matches no category, so it keeps the `guidance` validation
stored and has no `severity`.

It also returns the schedule's `reportStatus` and an `inProgress` flag, because only Report knows
when a report's last patient is done. `inProgress` is `true` until the schedule reaches `Submitted`
or `CompletedNotSubmitted`, which Report sets once every entry is complete; a deleted schedule
(including an aborted one) is not in progress. While it is `true`, the counts cover only the
patients validated so far. An empty list then means no counts yet, not no findings: the status row
is written just before the first patient's counts, and stays without totals if that patient's
counts fail until the message is retried. A category that no longer exists, and `uncategorized`, keep their stored title
and get no guidance. If the category list can't be read, the counts are still returned without
guidance and a warning is logged. The handler returns `400` for an id that isn't a GUID, and `404`
when the report schedule doesn't exist or has no stored counts, with the Problem detail saying
which.

**Drill-down:**
`GET /api/validation/facilities/{facilityId}/reports/{reportId}/categories/{categoryId}/issues` lists
a category's saved findings through their category link. Rubric findings carry no category unless
the category override is on, so when saved findings carry the id as their `check_id`, it lists
those instead, using the `(facility_id, report_id, check_id)` index. A finding saved with a
`check_id` belongs to that check alone: the `uncategorized` and category drill-downs leave it out,
as the live count below does.

The older `GET /api/validation/result/{facilityId}/{reportId}/category` still counts the saved
findings live, loading every one of them. A finding saved with a `check_id` is counted there under
its check and nowhere else, matching its stored count. Nothing in the Admin UI calls it. The E2E check below
uses it as the independent count.

## Retention

When Report asks for a report to be cleaned up, validation deletes what it stores for that report
(LEGLINK-1215). `ReportResultsDeletionService` does the delete.

### What is deleted

A request is either a scrub or a purge. A purge deletes everything; a scrub keeps the report-level
counts.

| Tables | Scrub | Purge |
|---|---|---|
| `result`, `result_category` | Deleted | Deleted |
| `patient_category_count` | Deleted | Deleted |
| `rubric_result`, `rubric_finding` | Deleted | Deleted |
| `legacy_shadow_result`, `legacy_shadow_finding`, `shadow_comparison_result` | Deleted | Deleted |
| `report_category_count`, `report_category_count_status` | Kept | Deleted |

- A scrub keeps the report-level counts because the screen still shows them after the findings are
  gone.
- A scrub deletes `patient_category_count` because those rows are only needed while a patient can
  be validated again, and that ends when its findings are deleted.
- Child rows are deleted before their parents, because no foreign key cascades. On a purge the
  status row is deleted last.

Never deleted:

- `rubric_result` rows that have no report id. These come from requests made without a subject.
- Anything in blob storage. Validation uses blob storage, but it owns no blob that is kept for a
  report, so there is nothing there for its cleanup to remove:
  - The pre-qualification `OperationOutcome` is added to the patient's NDJSON blob, which Report
    creates and owns. It goes when that blob goes, not through validation's cleanup.
  - Each shadow-comparison findings blob is deleted by `ShadowValidationConsumer` once the
    comparison has run, so normally none is left when retention runs.
  - The daily shadow-comparison CSV is one file per day, not per report.
- Configuration, such as categories and rubrics.

### How a report's rows are found

- Most tables are matched on facility id and report id. Their indexes are built that way.
- The rubric tables are matched on the report id alone. The `$rubric-validate` endpoint can save a
  result that has a report id and no facility id, and that row must be found too. A report id is a
  report schedule's GUID, so it identifies one report by itself.
- `V20261201__Add_rubric_result_report_index.sql` adds the index for that lookup,
  `ix_rubric_result_report_id`.

### Batches

- Rows are deleted 1,000 at a time. Each batch commits on its own.
- The size is deliberate. SQL Server replaces row locks with a table lock at about 5,000 locks on
  one index, and a table lock would block validation of other reports. Deleting a result also
  deletes its category links, and 1,000 results stay under the limit with up to 5 links each.
- If a batch fails, the batches before it stay deleted. The exception carries the number of rows
  deleted so far. Running the delete again removes the rest.
- The count returned is every row deleted, in every table, category links included.

### Answering a cleanup request

1. `RetentionCheckRequestedConsumer` reads a `RetentionCheckRequested` message. How it handles the
   request is in `AbstractRetentionParticipant`, which it shares with MeasureEval.
2. It runs the delete for each report in the request.
3. `RetentionCompletionProducer` sends one `RetentionCheckComplete`. Its key is the cleanup id and
   its `ServiceName` is `Validation`.

The messages and their rules are in [retention-events.md](retention-events.md) and the contract it
links. This is what validation does in each situation:

| Situation | What validation does |
|---|---|
| `Participants` lists services, and `Validation` is not one of them | Ignores the request. No reply. An empty or missing list means every service. |
| The message is a retry that another service asked for | Ignores it. No reply. See *Retries* in [retention-events.md](retention-events.md#retries). |
| The cleanup id was seen before (a re-send or a retry) | Processes it again. A report already cleaned up deletes nothing and is `Completed` with 0. |
| One report fails | Carries on with the other reports. That report is `Failed`, with the rows deleted before the failure. The request is not retried. |
| The database cannot be reached, or the reply cannot be sent | Retries the whole request through `RetentionCheckRequested-Retry`. No reply is sent while retries remain. |
| The retries run out | Replies with every report `Failed`, then moves the request to `RetentionCheckRequested-Error`. Each report's count is what the last attempt deleted for it before failing, and 0 if that attempt deleted nothing for it. Rows deleted by earlier attempts are not counted. |
| The request has no mode | The same, without retrying first: a retry cannot fix it. |
| The request has no reports, or its cleanup id is not a UUID | Moves it to `RetentionCheckRequested-Error` without retrying. There is no report or no cleanup id to reply about, so see the no-reply cases below. |

Details:

- **Retry delays** are the ones in `spring.kafka.retry`, shared with `ReadyForValidation`.
- **Error messages** in the reply are a description written by the service plus the exception's
  type. They never include the exception's own text. The full exception is in validation's log, on
  a line that names the cleanup id.
- **The offset is committed after the reply is sent.** A service killed part way through gets the
  request again and starts it from the beginning.
- **`recordsAffected` can be lower than the rows actually deleted.** Each reply counts what the
  attempt that sent it deleted, and a retry starts the request again from the first report. Rows an
  earlier attempt deleted are not counted again: a report that had already finished comes back
  `Completed` with 0, and one that was part way through comes back with only the rest. Report keeps
  the count from the latest reply. Do not read it as an exact audit total.
- **A request can be answered twice.** This happens when the service is stopped gracefully while a
  request is failing: the request is then on both the request topic and `-Retry`. Both replies are
  correct, because the second run deletes nothing and is `Completed` with 0.
- **Timestamps** in the reply are UTC, to the millisecond.
- **A large delete does not stall the consumer.** The work runs off the listener thread, as it does
  for `ReadyForValidation`.
- **The reply comes before the move to `-Error`.** A request is never on `-Error` unanswered. If
  that reply cannot be sent, the request is not moved and not acknowledged: the error is logged, the
  partition waits, and the request is delivered again after a restart or a rebalance. Report can
  therefore get `Failed` more than once for a request, or `Failed` followed by `Completed` when the
  second run succeeds. Both are correct, and Report keeps the `Completed`.

Two situations get no useful reply. Report re-sends a request that is not answered
(LEGLINK-1217), and that is what covers them:

- **The request cannot be read as JSON.** It is moved to `-Error` before the consumer sees it.
- **The request has no usable cleanup id or no reports.** Report matches a reply by its cleanup id
  and its report ids. Without a cleanup id or a report list nothing is sent; with an empty report
  list the reply lists no reports.

## Testing

- `CategoryCountJpaTest` and `CategoryCountServiceJpaTest` run against H2 in MSSQL mode. The service
  test runs with real transactions, including 16 patients of one report written concurrently, so
  the status-row lock and the first-insert race behave as they do in the consumer.
- `ReportResultsDeletionServiceJpaTest` covers the retention delete, also on H2 in MSSQL mode. It
  uses real transactions and a schema with its foreign keys, so it catches a wrong delete order
  and a batch that fails part way.
- `AbstractRetentionParticipantTest` and `RetentionCompletionProducerTest`, in `Java/shared`, cover the
  situations under *Answering a cleanup request*. `RetentionCheckRequestedConsumerTest` covers what is
  validation's own.
- `KafkaConfigTest` checks that validation can read a request on each of the three request topics
  and write the reply. The request samples are the ones the .NET contract test uses.
- `GetReportValidationCategoryCountsTests` covers the BFF handler.
- `ValidationResultsValidator` checks every Automation run's counts against its saved findings. A
  submitted category's stored total must equal its live count, since all its findings are saved. A
  non-submitted category's total must be at least its live count, since it also includes findings
  that weren't saved. Uncategorized findings are never saved, so they are skipped. Missing counts
  fail only when the report has saved findings. Above 100,000 saved findings
  (`CategoryCountComparisonLimit`) the live comparison is skipped and logged, because validation
  loads every finding of the report to count them live.
