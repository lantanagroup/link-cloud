import {
  ReportRetentionStatus,
  downloadBlockedReason,
  isClinicalDataUnavailable,
  rerunBlockedReason,
  retentionStatusBadgeClass,
  retentionStatusLabel,
  retentionStatusMessage
} from './retention-status';

describe('report retention status', () => {
  // A Report service that predates the field sends nothing, and such a report cannot be in a cleanup.
  [undefined, null, '', ReportRetentionStatus.None, 'SomethingNewer'].forEach(status => {
    it(`shows nothing and blocks nothing for ${JSON.stringify(status)}`, () => {
      expect(isClinicalDataUnavailable(status)).toBeFalse();
      expect(retentionStatusLabel(status)).toBe('');
      expect(retentionStatusBadgeClass(status)).toBe('');
      expect(retentionStatusMessage(status)).toBe('');
      expect(downloadBlockedReason(status)).toBe('');
      expect(rerunBlockedReason(status)).toBe('');
    });
  });

  it('says a scrubbed report lost its clinical data, not that the report was deleted', () => {
    const status = ReportRetentionStatus.Scrubbed;

    expect(isClinicalDataUnavailable(status)).toBeTrue();
    expect(retentionStatusLabel(status)).toBe('Clinical data removed');
    expect(retentionStatusBadgeClass(status)).toBe('retention-status-scrubbed');
    expect(retentionStatusMessage(status))
      .toBe("This report's clinical data has been removed under the data retention policy. The report and its history are kept.");
    expect(downloadBlockedReason(status)).toBe("Unavailable: this report's clinical data has been removed.");
    expect(rerunBlockedReason(status)).toBe('This report cannot be rerun: its clinical data has been removed.');
  });

  it('says a report in a cleanup is pending deletion', () => {
    const status = ReportRetentionStatus.PendingDeletion;

    expect(isClinicalDataUnavailable(status)).toBeTrue();
    expect(retentionStatusLabel(status)).toBe('Clinical data pending deletion');
    expect(retentionStatusBadgeClass(status)).toBe('retention-status-pendingDeletion');
    expect(retentionStatusMessage(status))
      .toBe("This report's clinical data is pending deletion and can no longer be downloaded. The report and its history are kept.");
    expect(downloadBlockedReason(status)).toBe("Unavailable: this report's clinical data is pending deletion.");
    expect(rerunBlockedReason(status)).toBe('This report cannot be rerun: its clinical data is pending deletion.');
  });

  // The words a reader would take to mean the report itself is gone.
  it('never calls the report deleted', () => {
    [ReportRetentionStatus.PendingDeletion, ReportRetentionStatus.Scrubbed].forEach(status => {
      [retentionStatusLabel(status), downloadBlockedReason(status), rerunBlockedReason(status)].forEach(text => {
        expect(text).not.toMatch(/report (was|has been|is) deleted/i);
        expect(text.toLowerCase()).toContain('clinical data');
      });
    });
  });
});
