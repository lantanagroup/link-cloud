import {
  NO_REPORT_STATUS_LABEL,
  REPORT_STATUS_OPTIONS,
  RESTORE_BLOCKED_REASON,
  RESTORE_NO_STATUS_REASON,
  ReportLifecycle,
  ReportStatus,
  canAbortReport,
  canCleanUpReport,
  canDownloadReport,
  canRerunReport,
  canRestoreReport,
  isReportingPeriodOpen,
  reportRestoreBlockedReason,
  reportStatusBadgeClass,
  reportStatusLabel
} from './report-status';

// LEGLINK-1236: the report screens show and decide by the report's lifecycle status. These rules mirror
// ReportStatusRules in DotNet/Shared, which the services enforce; ReportStatusRulesTests pins the same table.
describe('report status', () => {
  const report = (reportStatus: string | null | undefined, endOfReportPeriodJobHasRun: boolean, isDeleted = false): ReportLifecycle =>
    ({ reportStatus, endOfReportPeriodJobHasRun, isDeleted });

  describe('display', () => {
    it('gives every status a label and a badge', () => {
      for (const status of Object.values(ReportStatus)) {
        expect(reportStatusLabel(status)).withContext(status).not.toBe('');
        expect(reportStatusBadgeClass(status)).withContext(status).toContain(`report-status-`);
        expect(reportStatusBadgeClass(status)).withContext(status).not.toContain('report-status-none');
      }
      expect(reportStatusLabel(ReportStatus.CompletedNotSubmitted)).toBe('Completed (Submission Skipped)');
    });

    it('says a report with no status has none recorded, with the neutral badge', () => {
      for (const missing of [null, undefined, '']) {
        expect(reportStatusLabel(missing)).toBe(NO_REPORT_STATUS_LABEL);
        expect(reportStatusBadgeClass(missing)).toBe('report-status report-status-none');
      }
    });

    it('shows a status this build does not know as it came, with the neutral badge', () => {
      expect(reportStatusLabel('SomethingNew')).toBe('SomethingNew');
      expect(reportStatusBadgeClass('SomethingNew')).toBe('report-status report-status-none');
    });

    it('offers every status in the filter', () => {
      expect(REPORT_STATUS_OPTIONS).toEqual(Object.values(ReportStatus));
    });
  });

  // What a report that is not deleted offers. Pending alone does not decide: the flag does.
  const liveRows: { name: string; status: string | null; hasRun: boolean; abort: boolean; cleanUp: boolean; rerun: boolean }[] = [
    { name: 'Pending inside its reporting period', status: 'Pending', hasRun: false, abort: false, cleanUp: true, rerun: false },
    { name: 'Pending and in progress', status: 'Pending', hasRun: true, abort: true, cleanUp: false, rerun: false },
    { name: 'Completed', status: 'Completed', hasRun: true, abort: false, cleanUp: true, rerun: true },
    { name: 'CompletedNotSubmitted', status: 'CompletedNotSubmitted', hasRun: true, abort: false, cleanUp: true, rerun: true },
    { name: 'Failure', status: 'Failure', hasRun: true, abort: false, cleanUp: true, rerun: true },
    { name: 'Canceled', status: 'Canceled', hasRun: true, abort: false, cleanUp: false, rerun: false },
    { name: 'no status, flag set', status: null, hasRun: true, abort: false, cleanUp: false, rerun: false },
    { name: 'no status, flag not set', status: null, hasRun: false, abort: false, cleanUp: false, rerun: false }
  ];

  liveRows.forEach(row => {
    it(`a report that is ${row.name} offers abort=${row.abort}, clean up=${row.cleanUp}, rerun=${row.rerun}`, () => {
      const live = report(row.status, row.hasRun);

      expect(canAbortReport(live)).toBe(row.abort);
      expect(canCleanUpReport(live)).toBe(row.cleanUp);
      expect(canRerunReport(live)).toBe(row.rerun);
      // Never both: a report is stopped or cleaned up, not offered the two.
      expect(canAbortReport(live) && canCleanUpReport(live)).toBeFalse();
      expect(canRestoreReport(live)).withContext('a report that is not deleted has nothing to restore').toBeFalse();
    });
  });

  it('classifies every declared status, so a new one cannot slip through unconsidered', () => {
    const considered = new Set(liveRows.map(row => row.status).filter(status => !!status));
    expect([...considered].sort()).toEqual(Object.values(ReportStatus).sort());
  });

  // What a deleted report offers: Restore, unless it was in progress when it was deleted.
  const deletedRows: { name: string; status: string | null; hasRun: boolean; restore: boolean; reason: string }[] = [
    { name: 'was Pending inside its reporting period', status: 'Pending', hasRun: false, restore: true, reason: '' },
    // Abort stores Canceled. A report aborted before that was stored is still Pending with the flag true.
    { name: 'was aborted before Canceled was stored', status: 'Pending', hasRun: true, restore: false, reason: RESTORE_BLOCKED_REASON },
    { name: 'was Completed', status: 'Completed', hasRun: true, restore: true, reason: '' },
    // LEGLINK-2214: a finished report that was not submitted was never mid flight.
    { name: 'was CompletedNotSubmitted', status: 'CompletedNotSubmitted', hasRun: true, restore: true, reason: '' },
    { name: 'was Failure', status: 'Failure', hasRun: true, restore: true, reason: '' },
    { name: 'was aborted, so it is Canceled', status: 'Canceled', hasRun: true, restore: false, reason: RESTORE_BLOCKED_REASON },
    { name: 'has no status', status: null, hasRun: true, restore: false, reason: RESTORE_NO_STATUS_REASON }
  ];

  deletedRows.forEach(row => {
    it(`a deleted report that ${row.name} has restore=${row.restore}`, () => {
      const deleted = report(row.status, row.hasRun, true);

      expect(canRestoreReport(deleted)).toBe(row.restore);
      expect(reportRestoreBlockedReason(deleted)).toBe(row.reason);
      expect(canAbortReport(deleted)).toBeFalse();
      expect(canCleanUpReport(deleted)).toBeFalse();
    });
  });

  it('whatever can be cleaned up can be restored afterwards', () => {
    liveRows.filter(row => row.cleanUp).forEach(row => {
      expect(canRestoreReport(report(row.status, row.hasRun, true))).withContext(row.name).toBeTrue();
    });
  });

  it('says the reporting period is open only for a Pending report that is not deleted and whose flag is not set', () => {
    expect(isReportingPeriodOpen(report('Pending', false))).toBeTrue();
    expect(isReportingPeriodOpen(report('Pending', true))).toBeFalse();
    expect(isReportingPeriodOpen(report('Pending', false, true))).toBeFalse();
    expect(isReportingPeriodOpen(report('Completed', false))).toBeFalse();
    expect(isReportingPeriodOpen(report(null, false))).toBeFalse();
  });

  describe('download', () => {
    const completedOn = '2026-12-01T00:00:00Z';

    it('is available for a Completed or CompletedNotSubmitted report whose files are whole', () => {
      expect(canDownloadReport({ reportStatus: 'Completed', completedDate: completedOn })).toBeTrue();
      expect(canDownloadReport({ reportStatus: 'CompletedNotSubmitted', completedDate: completedOn })).toBeTrue();
    });

    // The status turns Completed when the last patient is final, before the manifest is written.
    it('is not available while a Completed report has no completed date', () => {
      expect(canDownloadReport({ reportStatus: 'Completed', completedDate: null })).toBeFalse();
      expect(canDownloadReport({ reportStatus: 'Completed' })).toBeFalse();
    });

    it('is not available for any other status, whatever its dates', () => {
      for (const status of ['Pending', 'Failure', 'Canceled', null, undefined]) {
        expect(canDownloadReport({ reportStatus: status, completedDate: completedOn })).withContext(String(status)).toBeFalse();
      }
    });
  });
});
