# Stuck report warning

Retention cleanup never selects a report that has not finished and has not been soft-deleted (see
[report-retention-dates.md](report-retention-dates.md)), so such a report keeps its clinical data
for as long as nobody acts on it. The Admin UI dashboard therefore warns when reports are stuck and
links to the list of them. The ticket is
[LEGLINK-1530](https://lantana.atlassian.net/browse/LEGLINK-1530); the Dev sub-task is
[LEGLINK-1589](https://lantana.atlassian.net/browse/LEGLINK-1589).

The warning only reports. It deletes nothing and changes no report.

## The rule

A report is stuck when all three hold:

- its report status is `Pending`: it has not finished. That covers a report still waiting for its
  reporting period to end and a report in progress;
- it is not soft-deleted, because a soft-deleted report has started its retention clock;
- the threshold has passed since the date the report was due to start finishing, which depends on
  whether it is ad hoc:

  | Report | The threshold runs from |
  | --- | --- |
  | Ad hoc (`AdHocType` is set) | its creation date |
  | Any other | the **later** of its reporting period end and its creation date |

The date it became stuck is that date plus the threshold. A report exactly on the boundary is not
stuck yet.

The rule reads the report status and the ad hoc type, not the older schedule status
([LEGLINK-1236](https://lantana.atlassian.net/browse/LEGLINK-1236)). Two things follow:

- A report whose patients have all finished is not stuck, whatever the outcome. That includes
  `Failure`, a report in which at least one patient failed: nothing more will happen to it, so it
  is not waiting on anything, and it gets no warning. Retention normally keeps it, with its data,
  until it is rerun or cleaned up. That comes from the older schedule status, which the retention
  dates are stamped from, not from the report status; see
  [report-retention-dates.md](report-retention-dates.md).
- A report with no report status is not stuck: nothing says it has not finished. Reports from
  before the report status existed are in that state until they are backfilled
  ([LEGLINK-1224](https://lantana.atlassian.net/browse/LEGLINK-1224)).

`GenerateReportListener` creates an ad hoc report with its `AdHocType` and with the end-of-period
flag already set, so it starts as soon as it is requested and does not wait for its reporting
period to end. Counting from the period end would delay the warning by however much of the period
is left ([LEGLINK-2045](https://lantana.atlassian.net/browse/LEGLINK-2045)). A scheduled report has
no `AdHocType`; it cannot finish before its period ends, so its period end counts.

The rule lives in `StuckReportRule` (`DotNet/Report/Domain`). The search applies it in SQL without
date arithmetic in the database: the report status is `Pending`, the creation date is before now
minus the threshold, and the report either is ad hoc or has its reporting period end before that
moment too. `StuckReportRule.StuckSince` works out the date for each record returned.

## The setting

`Report:StuckReportThreshold`, read by `StuckReportSettings`, default `P7D`. It is an ISO-8601
duration of weeks (`P2W`), or of days, hours, minutes and seconds (`P7D`, `PT12H`, `P1DT2H30M`).
Years and months are not accepted, because their length varies. It must be above zero and at most
365 days.

It is read once, when Report starts, so a changed value needs a restart. An invalid value does not
stop Report and does not switch the warning off: Report logs an error at startup and uses the
default.

## The API

No new endpoint. The existing report search gained one parameter, one field and one sort:

| Where | Change |
| --- | --- |
| Report `GET api/schedules/search` | `stuck=true` returns stuck reports only. It combines with every other filter, and it leaves soft-deleted reports out even with `includeDeleted=true`. |
| Same endpoint, every record | `stuckSince`: the date the report became stuck, or null. Returned whether or not `stuck` was asked for. |
| Same endpoint | `sortBy=StuckSince` orders by that date, with the report id settling ties ([LEGLINK-1945](https://lantana.atlassian.net/browse/LEGLINK-1945)). The Admin BFF and the SDK pass `sortBy` through unchanged. |
| Admin BFF `GET api/aggregate/reports/summaries` | Passes `stuck` through and returns `stuckSince`. |
| LinkSdk `IReportServiceClient.SearchSchedulesAsync` | Optional `stuck` argument; the model it returns carries `StuckSince`. |

The sort orders by the date the threshold runs from, which is the stuck date less the threshold: the
threshold is the same for every report, so the order is the same and SQL does no date arithmetic.
The creation date is cast to a `datetimeoffset` so that it is compared with the reporting period end
as an instant. Without `stuck=true` the sort still applies, by the date each report would become
stuck if it never finished, so finished and deleted reports, whose `stuckSince` is null, are mixed
in by that date. The Admin UI only offers the sort while the stuck filter is on.

The dashboard reads the count from the paging metadata: it asks for `stuck=true&pageSize=1` and
uses `metadata.totalCount`.

## The Admin UI

- **Dashboard** (`admin-dashboard`): on every visit it asks for the count. Above zero, it shows
  "N reports are stuck" with a link to `/reports?stuck=true`. There is nothing to dismiss; the
  warning goes away once no report is stuck. If the count cannot be read because of an outage or a
  server error, the dashboard shows no warning and no error. A 401 or 403 is handled as on every
  other page: the user is sent to `/login` or `/unauthorized`.
- **Reports** (`reports-dashboard`): a "Stuck only" filter, and a "Stuck Since" column while it is
  on. The column sorts in both directions like the other date columns; ascending puts the reports
  stuck the longest first. Turning the filter off removes the column, so a list sorted by it returns
  to the default order, newest first. The filter is kept in the address (`?stuck=true`), so the list
  can be linked to. While it is
  on, "Show deleted" is cleared and disabled, because a deleted report is never stuck. The existing
  row actions are how a stuck report is dealt with: Abort for a report in progress, Clean up for a
  report still waiting for its reporting period to end.

## Tests

| What | Where |
| --- | --- |
| Setting formats, limits and fallback | `UnitTests/Report/StuckReportSettingsTests.cs` |
| The rule and its boundary | `UnitTests/Report/StuckReportRuleTests.cs` |
| Endpoint: cutoff from the clock and threshold, `stuckSince` | `UnitTests/Report/ReportScheduleControllerStuckSearchTests.cs` |
| The SQL filter and the Stuck Since sort | `IntegrationTests/Report/Managers/ReportScheduledManagerStuckSearchTests.cs` |
| BFF pass-through | `UnitTests/Admin.BFF/Aggregation/GetReportSummariesStuckTests.cs` |
| SDK search | `UnitTests/LinkSdk/ReportServiceClientSearchTests.cs` |
| Dashboard warning, Reports filter and sort | `Web/Admin.UI/e2e/mocked/dashboard.spec.ts`, `reports-dashboard.spec.ts`, and the two component specs |

The SQL filter and the sort are tested on the SQL Server fixture, not the SQLite one the other
report search tests use: they compare `ReportEndDate`, a `datetimeoffset`, in the database, which
SQLite cannot translate.

## Trying it locally

Set `Report__StuckReportThreshold=PT5M` on the Report service and restart it. An unfinished ad hoc
report then counts as stuck five minutes after it was created, whenever its reporting
period ends. Any other unfinished report counts as stuck once its reporting period ended, and it
was created, more than five minutes ago.

In an environment that reads Azure App Configuration, change the value in the store instead: the
store outranks an environment variable set on the service.
