import {render, screen} from '@testing-library/react';
import {describe, expect, it} from 'vitest';
import {Alert} from './Alert';
import {ALERT_TONE} from '../shared/appConstants';

describe('Alert', () => {
  it('is announced at once for a problem', () => {
    render(<Alert tone={ALERT_TONE.DANGER} title="The connection test failed." body="Check the client secret." />);
    expect(screen.getByRole('alert').textContent).toContain('The connection test failed.');
  });

  it('is announced politely for information, with its items and actions', () => {
    render(
      <Alert tone={ALERT_TONE.INFO} title="2 values were not applied." items={['Row 3: unknown code', 'Row 9: duplicate']}>
        <button type="button">Download the list</button>
      </Alert>
    );
    const status = screen.getByRole('status');
    expect(status.querySelectorAll('li')).toHaveLength(2);
    expect(screen.getByRole('button', {name: 'Download the list'})).toBeTruthy();
  });
});
