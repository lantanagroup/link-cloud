import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {RadioGroup} from './RadioGroup';
import {RADIO_GROUP_VARIANT} from '../shared/appConstants';

const YES_NO = [
  {value: 'yes', label: 'Yes'},
  {value: 'no', label: 'No'}
];

describe('RadioGroup', () => {
  it('is a group named by its question, with no answer chosen', () => {
    render(<RadioGroup legend="Do you use Epic?" options={YES_NO} value={null} onChange={vi.fn()} />);
    expect(screen.getByRole('group', {name: 'Do you use Epic?'})).toBeTruthy();
    expect(screen.getAllByRole('radio').some(radio => (radio as HTMLInputElement).checked)).toBe(false);
  });

  it('reports the chosen option', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<RadioGroup legend="Do you use Epic?" options={YES_NO} value="yes" onChange={onChange} />);

    expect((screen.getByRole('radio', {name: 'Yes'}) as HTMLInputElement).checked).toBe(true);
    await user.click(screen.getByRole('radio', {name: 'No'}));
    expect(onChange).toHaveBeenLastCalledWith('no');
  });

  it('describes each card by its second line', () => {
    render(
      <RadioGroup
        legend="EHR system"
        variant={RADIO_GROUP_VARIANT.CARDS}
        options={[{value: 'epic', label: 'Epic', description: 'Most common'}]}
        value={null}
        onChange={vi.fn()}
      />
    );
    const radio = screen.getByRole('radio', {name: 'Epic'});
    expect(document.getElementById(radio.getAttribute('aria-describedby') ?? '')?.textContent).toBe('Most common');
  });

  it('links its error to the group', () => {
    render(<RadioGroup legend="Do you use Epic?" options={YES_NO} value={null} error="Choose an answer." onChange={vi.fn()} />);
    const group = screen.getByRole('group', {name: 'Do you use Epic?'});
    expect(document.getElementById(group.getAttribute('aria-describedby') ?? '')?.textContent).toBe('Choose an answer.');
  });
});
