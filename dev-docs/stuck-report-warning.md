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

- its status is not `Submitted` or `CompletedNotSubmitted` (`ScheduleStatusExtensions.TerminalStatuses`),
  so `New`, `Scheduled` and `EndOfPeriod` all count;
- it is not soft-deleted, because a soft-deleted report has started its retention clock;
- the threshold has passed since the **later** of its reporting period end and its creation date.
  Creation matters for an ad hoc report requested for a period that has already ended.

The date it became stuck is that later date plus the threshold. A report exactly on the boundary is
not stuck yet.

The rule lives in `StuckReportRule` (`DotNet/Report/Domain`). The search applies it in SQL as
"both dates are before now minus the threshold", which is the same test without date arithmetic in
the database, and `StuckReportRule.StuckSince` works out the date for each record returned.

## The setting

`Report:StuckReportThreshold`, read by `StuckReportSettings`, default `P7D`. It is an ISO-8601
duration of weeks (`P2W`), or of days, hours, minutes and seconds (`P7D`, `PT12H`, `P1DT2H30M`).
Years and months are not accepted, because their length varies. It must be above zero and at most
365 days.

It is read once, when Report starts, so a changed value needs a restart. An invalid value does not
stop Report and does not switch the warning off: Report logs an error at startup and uses the
default.

## The API

No new endpoint. The existing report search gained one parameter and one field:

| Where | Change |
| --- | --- |
| Report `GET api/schedules/search` | `stuck=true` returns stuck reports only. It combines with every other filter, and it leaves soft-deleted reports out even with `includeDeleted=true`. |
| Same endpoint, every record | `stuckSince`: the date the report became stuck, or null. Returned whether or not `stuck` was asked for. |
| Admin BFF `GET api/aggregate/reports/summaries` | Passes `stuck` through and returns `stuckSince`. |
| LinkSdk `IReportServiceClient.SearchSchedulesAsync` | Optional `stuck` argument; the model it returns carries `StuckSince`. |

The dashboard reads the count from the paging metadata: it asks for `stuck=true&pageSize=1` and
uses `metadata.totalCount`.

## The Admin UI

- **Dashboard** (`admin-dashboard`): on every visit it asks for the count. Above zero, it shows
  "N reports are stuck" with a link to `/reports?stuck=true`. There is nothing to dismiss; the
  warning goes away once no report is stuck. If the count cannot be read because of an outage or a
  server error, the dashboard shows no warning and no error. A 401 or 403 is handled as on every
  other page: the user is sent to `/login` or `/unauthorized`.
- **Reports** (`reports-dashboard`): a "Stuck only" filter, and a "Stuck Since" column while it is
  on. The filter is kept in the address (`?stuck=true`), so the list can be linked to. While it is
  on, "Show deleted" is cleared and disabled, because a deleted report is never stuck. The existing
  row actions are how a stuck report is dealt with: Abort for `New` and `EndOfPeriod`, Clean up for
  `Scheduled`.

## Tests

| What | Where |
| --- | --- |
| Setting formats, limits and fallback | `UnitTests/Report/StuckReportSettingsTests.cs` |
| The rule and its boundary | `UnitTests/Report/StuckReportRuleTests.cs` |
| Endpoint: cutoff from the clock and threshold, `stuckSince` | `UnitTests/Report/ReportScheduleControllerStuckSearchTests.cs` |
| The SQL filter | `IntegrationTests/Report/Managers/ReportScheduledManagerStuckSearchTests.cs` |
| BFF pass-through | `UnitTests/Admin.BFF/Aggregation/GetReportSummariesStuckTests.cs` |
| SDK search | `UnitTests/LinkSdk/ReportServiceClientSearchTests.cs` |
| Dashboard warning, Reports filter | `Web/Admin.UI/e2e/mocked/dashboard.spec.ts`, `reports-dashboard.spec.ts`, and the two component specs |

The SQL filter is tested on the SQL Server fixture, not the SQLite one the other report search
tests use: it compares `ReportEndDate`, a `datetimeoffset`, in the database, which SQLite cannot
translate.

## Trying it locally

Set `Report__StuckReportThreshold=PT5M` on the Report service and restart it. Any unfinished report
whose reporting period ended, and which was created, more than five minutes ago then counts as
stuck.
