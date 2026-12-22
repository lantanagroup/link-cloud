import { RetentionInitiatedBy, RetentionRunStatus } from './retention-run.interface';
import {
  isShorterRetentionWindow,
  missingCompletionLabel,
  retentionCutoff,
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

  it('compares windows by their cutoffs', () => {
    const now = new Date('2026-12-21T15:00:00Z');

    expect(isShorterRetentionWindow('P3D', 'P3M', now)).toBeTrue();
    expect(isShorterRetentionWindow('P90D', 'P3M', now)).toBeTrue();
    expect(isShorterRetentionWindow('P92D', 'P3M', now)).toBeFalse();
    expect(isShorterRetentionWindow('P3M', 'P3M', now)).toBeFalse();
    expect(isShorterRetentionWindow('P4M', 'P90D', now)).toBeFalse();
  });

  it('counts months by the calendar, as the Report service does', () => {
    const july = new Date('2026-07-01T00:00:00Z');

    expect(retentionCutoff('P3M', july)).toEqual(new Date('2026-04-01T00:00:00Z'));
    expect(retentionCutoff('P90D', july)).toEqual(new Date('2026-04-02T00:00:00Z'));
    expect(isShorterRetentionWindow('P90D', 'P3M', july)).toBeTrue();
    expect(isShorterRetentionWindow('P91D', 'P3M', july)).toBeFalse();
  });

  it('ends a month on the last day of a shorter month', () => {
    expect(retentionCutoff('P1M', new Date('2026-03-31T10:30:00Z'))).toEqual(new Date('2026-02-28T10:30:00Z'));
    expect(retentionCutoff('P1M', new Date('2028-03-31T10:30:00Z'))).toEqual(new Date('2028-02-29T10:30:00Z'));
    expect(retentionCutoff('P2M', new Date('2027-01-15T08:00:00Z'))).toEqual(new Date('2026-11-15T08:00:00Z'));
  });

  it('does not call a window shorter when either one cannot be read', () => {
    expect(isShorterRetentionWindow('P1D', null)).toBeFalse();
    expect(isShorterRetentionWindow('P1W', 'P3M')).toBeFalse();
  });
});
