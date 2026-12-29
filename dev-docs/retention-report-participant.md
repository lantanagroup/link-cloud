# Report as a retention participant

Report runs retention cleanups, and it is also one of the services asked to delete data. This page covers
that second part, built under [LEGLINK-1213](https://lantana.atlassian.net/browse/LEGLINK-1213): Report
consumes its own `RetentionCheckRequested`, deletes the files in each listed report's folder, and replies
with one `RetentionCheckComplete`. The messages are in [retention-events.md](retention-events.md). How Report
selects reports and records the replies is in [retention-check.md](retention-check.md) and
[retention-cleanup-record.md](retention-cleanup-record.md).

## What is deleted

| Where | Scrub or purge |
|---|---|
| The report's folder in the **internal** blob container | Every file: the patient bundles, `manifest.ndjson`, and the `patient-<id>-<type>.mr` files MeasureEval writes there |
| The **external** blob container | Never touched. Report has no client for it. |
| Report's database | Nothing. The report is only read. |

The count in the reply is the number of files deleted.

On a storage account with hierarchical namespace enabled (ADLS Gen2), directories are real objects: a listing
includes them, marked with the metadata `hdi_isfolder=true`, and deleting one that is not empty fails with
`409 DirectoryIsNotEmpty`. Report therefore deletes the files first, then the directories, deepest first, and the
report's own folder last. Directories are not counted. Azurite has a flat namespace, so the integration tests do
not cover this.

A purge deletes the same files as a scrub. Report's rows go last, after every participant has answered
(LEGLINK-1319).

These tables have rows for each patient, and all of them outlive a scrub unchanged:

| Table | What it holds for a patient |
|---|---|
| `ReportEntry` | The patient id, reporting, submission and validation statuses, an error message, and the bundle's location |
| `EntryMeasureReport` | For each measure: the measure report's id, status and file location |
| `ResourceCount` | For each measure report: the number of resources of each type |
| `MeasureReportPopulation` | For each population: the measure report's id and the population count. No patient id. |
| `ReportEntryMappingOutcome` | The patient id, the mapping statuses, and JSON details that name the patient's locations and list the codes that were or were not mapped |
| `ReportResource` | The patient id, and the type and id of each resource in the patient's measure reports. Not written since 0.6, so only older reports have rows. |

The stored file locations also stay: `PayloadRootUri`, `AggregateReportUri`, `AggregateReportBlobName`,
`MeasureReportUri` and `MeasureReportFileName`. They point at files that are gone. Code that follows them must
check `RetentionStatus` first. `PayloadRootUri` is needed to process a report again.

The delete is only as permanent as the storage account makes it. With blob soft delete or versioning enabled,
Azure keeps a copy after Report's delete.

## What is refused

`ReportRetentionScrubber` and `BlobStorageService.ResolveReportPrefix` refuse a report when they cannot be sure
whose files they would delete. A refused report is answered `Failed` with the reason, and nothing is deleted
for it. The other reports in the request carry on.

| Reason in the reply | Cause |
|---|---|
| The report is not pending deletion | Its `RetentionStatus` is `None`. A cleanup sets `PendingDeletion` before it asks, so no cleanup asked for this report. |
| The report belongs to a different facility | The request pairs the report with the wrong facility. |
| The report's payload root is not in the internal container | `PayloadRootUri` names another container or storage account. |
| The report's payload root is not under the configured blob root | `InternalBlobStorage:BlobRoot` changed after the report was created. Its files are still under the old root. |
| The report's payload root does not end in the report's id | Folders created before LNK-4152 (August 2025) can be shared by several reports. |
| The report's payload root is not a valid URI | Bad data. |
| Internal storage is not configured | `InternalBlobStorage:ConnectionString` is missing. |

A report that no longer exists is answered `Completed` with 0.

## Answering a request

`RetentionCheckRequestedListener` commits a request only after Kafka has acknowledged its reply, or its copy on
`-Retry` or `-Error`, or after finding that it needs neither:

| Situation | What Report does |
|---|---|
| `Participants` lists services, and `Report` is not one of them | Ignores the request. No reply. |
| The cleanup id was seen before | Processes it again. A report with nothing left is `Completed` with 0. |
| One report fails, for example because storage refuses to delete a file | Answers that report `Failed`, with the number of files deleted before the failure, and carries on. No retry. |
| Storage or the database is unreachable, throttled or timing out | Stops, and sends the whole request to `RetentionCheckRequested-Retry`. No reply yet. |
| The same, and no retries are left | Replies with every report `Failed`, then sends the request to `RetentionCheckRequested-Error`. |
| The reply, or the copy for `-Retry` or `-Error`, cannot be sent | Does not commit. Reads the same request again after 30 seconds, until it goes through. Later requests on that partition wait. |
| Report is stopped part way through | Does not reply or commit. The request is read again after the restart. |
| A report id is missing or is not a UUID | Leaves that report out of the reply, with a warning. |
| The request cannot be read, the cleanup id is not a UUID, the mode is unknown, or there are no reports | Sends the request to `-Error` without a reply. |

`RetentionParticipantRules` decides which failures stop the whole request, and whether a retry is left. The
retries are Report's usual ones, `ConsumerSettings:ConsumerRetryDuration`. The rule must match the shared
`RetryListener`: if the listener allowed one retry more, `RetryListener` would dead-letter the request and
nobody would reply.

The error messages in the reply and in the Kafka headers are fixed texts plus the exception's type. Storage
errors quote file names, and those contain patient ids. The full exception is in Report's log, with the
cleanup id.

### Keeping retries to Report

Every participant reads `RetentionCheckRequested`, and .NET retries go back to that topic. Report therefore
changes the copy it sends to `-Retry`: `Participants` becomes `["Report"]`, so the other services ignore it, and
`X-Exception-Service` is set to `Report`, because `RetryListener` drops a retry stamped by another service.

Report's `RetryListener` also reads the Java participants' retries from the same `-Retry` topic. It skips those
stamped with another service's name. One with no stamp goes back to the request topic, where every service it
is addressed to processes it again. That is harmless, but it is wasted work.

### Long requests

The request is processed between two polls, so `MaxPollIntervalMs` is raised to 15 minutes. If a request takes
longer than that, Kafka gives it to another instance, and both reply. Both replies are correct.

Report's `KafkaListenerHealth:MaxBusyTime` is `PT30M`, twice that. At the usual `PT10M`, `/health/live` would fail
during a long request and Kubernetes would restart Report part way through it. The setting covers every listener in
Report, so a stuck one is also noticed only after 30 minutes. A test checks that it stays above the poll interval.

The listener starts from the earliest request when its group has no committed offset. Requests that Report
published before this listener was first deployed are answered too, for as long as the topic keeps them.

## Settings

| Key | Default | Meaning |
|---|---|---|
| `Retention:Participant:BlobDeleteParallelism` | `16` | How many of a report's files are deleted at once, from 1 to 128. Read at startup. An invalid value is logged as an error and the default is used. |

## Tests

| Test class | Covers |
|---|---|
| `UnitTests.Report.RetentionCheckRequestedListenerTests` | Every situation under *Answering a request*: what goes to which topic, in what order, and what is committed. |
| `UnitTests.Report.RetentionParticipantRulesTests` | Which failures are retried, and which attempt is the last. |
| `UnitTests.Report.ReportBlobStorageServicePrefixTests` | Which folders are refused. |
| `UnitTests.Report.ReportBlobStorageServiceDeleteTests` | The delete on hierarchical namespace, against a simulated container: files before directories, what is counted, and what is left alone. |
| `UnitTests.Report.RetentionCheckCompleteProducerTests` | The reply, and its error messages. |
| `UnitTests.Report.RetentionParticipantSettingsTests` | The setting and its limits. |
| `IntegrationTests.Report.Managers.ReportRetentionScrubberTests` | The delete, on Azurite and SQL Server: other reports, the external container and every database row are left as they were. |

## Checking it by hand

Start a cleanup with a manual run; see [Manual runs](retention-check.md#manual-runs).

- **A normal cleanup:** submit a report. Move its `CompletedDate` back two days in `link-report`. Send
  `{"window": "P1D"}` to `POST /api/report/retention-runs`. This cleans up every report in the database that is
  more than a day old. After the run, the report's folder is gone from the internal container, the external
  container is unchanged, and Report's row in `RetentionCleanupResult` is `Completed`.
- **The same request twice:** copy the `RetentionCheckRequested` message in Kafka UI and produce it again.
  Report replies a second time, with 0 for every report.
- **One report failing:** change one report's `PayloadRootUri` to name another container. That report is
  `Failed`, the others are `Completed`, and nothing is retried.
- **A storage outage:** stop Azurite and produce a copied request. It goes to `RetentionCheckRequested-Retry` once
  for each configured wait. Then one reply lists every report as `Failed`, and the request is on
  `RetentionCheckRequested-Error`. The storage client has retries of its own, so each attempt can take most of a
  minute before it fails.
- **A request made by hand:** set the report's `RetentionStatus` to `PendingDeletion` first. Otherwise it is refused.
