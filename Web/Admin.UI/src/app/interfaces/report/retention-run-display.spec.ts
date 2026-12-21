import { RetentionInitiatedBy, RetentionRunStatus } from './retention-run.interface';
import {
  isShorterRetentionWindow,
  missingCompletionLabel,
  retentionRunStatusDisplay,
  retentionTriggerLabel,
  retentionWindowLabel
} from './retention-run-display';

describe('retention run display', () => {
  const windows: [string | null, string][] = [
    ['P3M', '3 months'],
    ['P1M', '1 month'],
    ['P90D', '90 days'],
    ['P1D', '1 day'],
    ['P2W', '2 weeks'],
    ['P1Y', '1 year'],
    ['P1Y6M', 'P1Y6M'],
    [null, 'Not applicable']
  ];

  windows.forEach(([window, expected]) => {
    it(`shows the window ${window} as "${expected}"`, () => {
      expect(retentionWindowLabel(window)).toBe(expected);
    });
  });

  it('marks only the statuses with a failure as a problem', () => {
    const problems = (['InProgress', 'Completed', 'Partial', 'Failed'] as RetentionRunStatus[])
      .filter(status => retentionRunStatusDisplay(status, true).isProblem);

    expect(problems).toEqual(['Partial', 'Failed']);
  });

  it('labels every trigger', () => {
    const labels = (['Scheduled', 'Manual', 'SingleReport'] as RetentionInitiatedBy[]).map(retentionTriggerLabel);

    expect(labels).toEqual(['Scheduled', 'Requested', 'Single report']);
  });

  it('shows a value it does not know as it is', () => {
    expect(retentionRunStatusDisplay('Paused' as RetentionRunStatus, true).label).toBe('Paused');
    expect(retentionTriggerLabel('Replay' as RetentionInitiatedBy)).toBe('Replay');
  });

  it('does not call unfinished work in progress when nobody is expected to reply', () => {
    expect(retentionRunStatusDisplay('InProgress', true).label).toBe('In progress');
    expect(retentionRunStatusDisplay('InProgress', false).label).toBe('Not finished');
    expect(retentionRunStatusDisplay('Partial', false).label).toBe('Partly failed');
  });

  it('tells a run that still works from one that ended without completing', () => {
    expect(missingCompletionLabel(true)).toBe('In progress');
    expect(missingCompletionLabel(false)).toBe('Not completed');
  });

  it('compares windows, counting a month as 30 days', () => {
    expect(isShorterRetentionWindow('P3D', 'P3M')).toBeTrue();
    expect(isShorterRetentionWindow('P89D', 'P3M')).toBeTrue();
    expect(isShorterRetentionWindow('P90D', 'P3M')).toBeFalse();
    expect(isShorterRetentionWindow('P3M', 'P3M')).toBeFalse();
    expect(isShorterRetentionWindow('P4M', 'P90D')).toBeFalse();
  });

  it('does not call a window shorter when either one cannot be read', () => {
    expect(isShorterRetentionWindow('P1D', null)).toBeFalse();
    expect(isShorterRetentionWindow('P1W', 'P3M')).toBeFalse();
  });
});
