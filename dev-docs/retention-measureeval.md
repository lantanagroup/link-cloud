# Retention in MeasureEval

MeasureEval stores every FHIR resource it evaluates, which makes its `resource` collection the largest
store of patient data in Link. When Report asks for a report to be cleaned up, MeasureEval deletes that
report's resources ([LEGLINK-1214](https://lantana.atlassian.net/browse/LEGLINK-1214)).
`ReportClinicalDataDeletionService` does the delete. The messages, and how a request is retried and
answered, are the same for every participant: see [retention-events.md](retention-events.md).

## What is deleted

| Collection | Scrub | Purge |
|---|---|---|
| `resource` | Deleted, once no other report needs them | The same |
| `patientReportingEvaluationStatus` | Kept, with `clinicalDataRemovedDate` set on the report's entries | The report's entries are removed. A document that lists no other report is deleted. |

The count in the reply is the resources deleted, plus the status documents deleted on a purge.

Not deleted here:

- The `patient-<id>-<type>.mr` blobs MeasureEval writes to the report's folder. Report deletes those.
- Entries in the shared resource cache (Redis or blob storage). They are transient, and DataAcquisition
  and Normalization use them too.

## How a report's resources are found

A resource carries a facility and a correlation, but no report. The report's status documents say which
correlations are its own. They are found through an index on `reports.reportTrackingId`.

That index does not include the facility, although the query does. Cosmos DB for MongoDB does not support
[compound indexes over arrays](https://learn.microsoft.com/en-us/azure/cosmos-db/mongodb/indexing), and
`reports` is an array. A local MongoDB does build one, so a mistake here only shows up in Azure. A report
id is a GUID, so the index is selective without it.

## A correlation can belong to several reports

QueryDispatch sends one request per discharge, covering every report period open for the facility. A
facility with a weekly and a monthly report therefore has one correlation, one status document and one set
of resources for both.

So a correlation's resources are deleted only when **every** report on its status document has a
`clinicalDataRemovedDate`. A report that is cleaned up first is still answered `Completed`, with a count
that leaves the shared resources out. The last report to be cleaned up takes them with it.

A report that never becomes eligible for retention keeps the resources of every correlation it shares.

## The order of the steps

For each of the report's status documents:

1. Set `clinicalDataRemovedDate` on the report's entries that have none, and read the document back in the
   same operation. If two reports that share it are cleaned up at once, the second sees both dates.
2. If every entry has a date, delete the correlation's resources, a batch at a time, until none are left.
3. On a purge, remove the report's entries if the document still lists another report, and otherwise delete
   the document. The last report is never removed on its own: a document that lists none could not be found
   again.

A run that stops anywhere can be repeated, and the next one finishes the job.

## Regenerating

Regenerating evaluates the previous report's stored resources, so a report that was cleaned up cannot be
regenerated. The Admin UI disables the button. If a request arrives anyway, MeasureEval refuses it and it
goes to `EvaluationRequested-Error`. Without that check it would evaluate nothing and record the patient as
not reportable. It checks again after reading the resources, in case a cleanup started in between.

A regenerated report stores no resources of its own: it was evaluated from the original's. Its results stay
when the original is cleaned up, and cleaning up the regenerated report deletes 0 resources.

## Throttling

Cosmos DB rejects a call once the collection has used its throughput. `CosmosThrottle` repeats the call
after a wait: the time the database asks for or an exponential backoff, whichever is longer. It recognizes
two error codes:

- `16500`: the request rate is too large.
- `50`: the same, when the account has
  [Server Side Retry](https://learn.microsoft.com/en-us/azure/cosmos-db/mongodb/prevent-rate-limiting-errors)
  enabled. Cosmos DB then retries by itself for 60 seconds first.

If the tries run out, the whole request fails and goes to `RetentionCheckRequested-Retry`, because every
report in it would hit the same limit. A database that cannot be reached is treated the same way. Any other
failure fails only the report it happened on.

A throttled batch can have been partly deleted. Those resources are gone but not counted, so the count in a
reply can be lower than the number deleted.

## Settings

All are optional, and read at startup. A value out of range stops the service from starting.

| Key | Default | Meaning |
|---|---|---|
| `link.retention.delete-batch-size` | `500` | Resources deleted by one call, from 1 to 5000. |
| `link.retention.correlation-page-size` | `100` | Status documents read by one call, from 1 to 5000. |
| `link.retention.throttle-max-attempts` | `10` | Tries of a throttled call, the first included. |
| `link.retention.throttle-max-backoff` | `PT30S` | The longest wait before a try. |

## Long requests

A long request does not exceed the consumer's poll interval. The listener hands the request to another
thread and goes back to polling, and the offset is committed after the reply is sent.

A **rebalance** can still give the request to a second instance while the first is working on it, for
example during a deployment. The second run finds less to delete and replies too. Both replies are correct.

On shutdown the service waits 30 seconds for the request to finish. After that the delete stops before its
next database call, and the request is delivered again.

## Testing

- `ReportClinicalDataDeletionServiceMongoTest` runs against a real MongoDB in Testcontainers, so it needs
  Docker. It makes MongoDB fail commands with code 16500 or drop the connection.
- `ReportClinicalDataDeletionPerfTest` times a cleanup of 25 reports. It runs only when asked to; its
  Javadoc has the command, and how to point it at a Cosmos DB account.

To check it by hand, look at the `resource` and `patientReportingEvaluationStatus` collections before and
after a cleanup:

- **A shared correlation:** configure two overlapping schedules for one facility, so that one discharge
  feeds both reports. Clean up one, and the shared resources stay. Clean up the other, and they go.
- **A failure and a rerun:** stop MongoDB and send a request. It goes to `RetentionCheckRequested-Retry`,
  with `Participants` and the `X-Exception-Service` header both naming MeasureEval. Start MongoDB before the
  retries run out, and the reply is `Completed`. Leave it stopped, and the reply lists every report as
  `Failed` and the request moves to `-Error`.
- **A failure part way through a report:** set `link.retention.delete-batch-size` to 1, use a report with a
  few hundred resources, and stop MongoDB during the delete.
- **Throttling:** a local MongoDB never throttles. In Azure, lower the collection's throughput for a while
  and look for `Database call throttled; retrying after` in the log, at debug level.
