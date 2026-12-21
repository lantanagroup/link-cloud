import { IRubricLifecycleEvent } from '../../../interfaces/validation/rubric.interface';
import { dayLabel, filterEvents } from './rubric-history-dialog.component';

const event = (eventId: string, semver: string, action: IRubricLifecycleEvent['action']): IRubricLifecycleEvent =>
  ({ eventId, semver, action, occurredAt: '2026-12-01T10:00:00Z' });

describe('rubric history dialog', () => {
  const events = [event('a', '1.0.0', 'REGISTERED'), event('b', '1.0.0', 'PUBLISHED'), event('c', '1.1.0', 'REGISTERED')];

  it('keeps every event when nothing is chosen', () => {
    expect(filterEvents(events, '', '').length).toBe(3);
  });

  it('keeps the events of one version and one kind of change', () => {
    expect(filterEvents(events, '1.0.0', '').map(e => e.eventId)).toEqual(['a', 'b']);
    expect(filterEvents(events, '', 'REGISTERED').map(e => e.eventId)).toEqual(['a', 'c']);
    expect(filterEvents(events, '1.1.0', 'PUBLISHED')).toEqual([]);
  });

  it('calls a time today or yesterday by that name, in local time', () => {
    const now = new Date(2026, 11, 16, 9, 0);
    expect(dayLabel(new Date(2026, 11, 16, 0, 5).toISOString(), now)).toBe('Today');
    expect(dayLabel(new Date(2026, 11, 15, 23, 55).toISOString(), now)).toBe('Yesterday');
    expect(dayLabel(new Date(2026, 11, 14, 12, 0).toISOString(), now)).toBeNull();
  });
});
