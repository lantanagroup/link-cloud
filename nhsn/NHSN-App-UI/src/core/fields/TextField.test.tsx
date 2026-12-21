import {useState} from 'react';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {TextField} from './TextField';
import {FIELD_NOTE_TONE, TEXT_FIELD_TYPE} from '../shared/appConstants';

function Controlled({onChange = vi.fn(), maxLength}: {onChange?: (value: string) => void; maxLength?: number}) {
  const [value, setValue] = useState('');
  return (
    <TextField
      label="Notes"
      type={TEXT_FIELD_TYPE.MULTILINE}
      value={value}
      maxLength={maxLength}
      onChange={next => {
        setValue(next);
        onChange(next);
      }}
    />
  );
}

describe('TextField', () => {
  it('is named by its label and marked required', () => {
    render(<TextField label="Facility name" value="" onChange={vi.fn()} />);
    const input = screen.getByRole('textbox', {name: 'Facility name'});
    expect(input.hasAttribute('required')).toBe(true);
  });

  it('links its hint and error and marks itself invalid', () => {
    render(<TextField label="Base URL" value="x" hint="The FHIR server's base address." error="Enter a full URL." onChange={vi.fn()} />);
    const input = screen.getByRole('textbox', {name: 'Base URL'});
    const described = (input.getAttribute('aria-describedby') ?? '').split(' ').map(id => document.getElementById(id)?.textContent);
    expect(described).toEqual(["The FHIR server's base address.", 'Enter a full URL.']);
    expect(input.getAttribute('aria-invalid')).toBe('true');
  });

  it('shows a note when there is no error', () => {
    render(<TextField label="Pull time" type={TEXT_FIELD_TYPE.TIME} value="02:00" note={{tone: FIELD_NOTE_TONE.NOTE, text: 'In America/New York.'}} onChange={vi.fn()} />);
    expect(screen.getByText('In America/New York.')).toBeTruthy();
  });

  it('reports what is typed and counts it against the limit', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Controlled onChange={onChange} maxLength={20} />);

    await user.type(screen.getByRole('textbox', {name: 'Notes'}), 'abc');
    expect(onChange).toHaveBeenLastCalledWith('abc');
    expect(screen.getByText('3 / 20')).toBeTruthy();
  });

  it('is a search box when asked', () => {
    render(<TextField label="Search patients" type={TEXT_FIELD_TYPE.SEARCH} value="" required={false} onChange={vi.fn()} />);
    expect(screen.getByRole('searchbox', {name: 'Search patients'})).toBeTruthy();
  });
});
