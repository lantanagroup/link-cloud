import {render, screen} from '@testing-library/react';
import {describe, expect, it} from 'vitest';
import {FieldError, FieldFrame, FieldMessage, GroupFrame, RequiredMark, fieldDescribedBy} from './layout';
import {FIELD_NOTE_ICON_SIZE, FIELD_NOTE_TONE, ICON_NAME} from '../shared/appConstants';
import {Icon} from './Icon';

describe('RequiredMark', () => {
  it('is an asterisk hidden from screen readers', () => {
    const {container} = render(<RequiredMark />);
    const mark = container.firstElementChild;
    expect(mark?.textContent).toBe('*');
    expect(mark?.getAttribute('aria-hidden')).toBe('true');
  });
});

describe('FieldMessage', () => {
  it('shows the text with a decorative icon, so the text alone carries the meaning', () => {
    const {container} = render(<FieldMessage tone={FIELD_NOTE_TONE.SUCCESS} text="Located · 18 patients" />);
    expect(screen.getByText('Located · 18 patients')).toBeTruthy();
    expect(container.querySelector('svg')?.getAttribute('aria-hidden')).toBe('true');
  });

  it('marks an error apart from a note', () => {
    const {container: error} = render(<FieldMessage tone={null} text="Enter a code." />);
    const {container: note} = render(<FieldMessage tone={FIELD_NOTE_TONE.NOTE} text="Optional." />);
    expect(error.firstElementChild?.className).toContain('nhsn-link__ds-field-message--error');
    expect(note.firstElementChild?.className).not.toContain('nhsn-link__ds-field-message--error');
  });
});

describe('FieldMessage icon', () => {
  const drawn = (container: HTMLElement) => container.querySelector('svg')?.innerHTML;

  it('is the cross for an error and the triangle for a warning', () => {
    const {container: error} = render(<FieldMessage tone={null} text="Enter a code." />);
    const {container: warning} = render(<FieldMessage tone={FIELD_NOTE_TONE.WARNING} text="Check this." />);
    const {container: cross} = render(<Icon name={ICON_NAME.CLOSE} size={FIELD_NOTE_ICON_SIZE} />);
    const {container: triangle} = render(<Icon name={ICON_NAME.ALERT} size={FIELD_NOTE_ICON_SIZE} />);
    expect(drawn(error)).toBe(drawn(cross));
    expect(drawn(warning)).toBe(drawn(triangle));
  });
});

describe('FieldError', () => {
  it('shows the error under the id a control points at', () => {
    const {container} = render(<FieldError id="code-message" text="Enter a code." className="nhsn-link__ds-field-error" />);
    expect(container.querySelector('#code-message')?.textContent).toBe('Enter a code.');
    expect(container.querySelector('.nhsn-link__ds-field-message--error')).toBeTruthy();
  });
});

describe('fieldDescribedBy', () => {
  it('points at the hint, the message and any extra id', () => {
    expect(fieldDescribedBy('f', {hint: 'Hint', error: 'Error'}, 'f-count')).toBe('f-hint f-message f-count');
    expect(fieldDescribedBy('f', {note: {tone: FIELD_NOTE_TONE.NOTE, text: 'Note'}})).toBe('f-message');
    expect(fieldDescribedBy('f', {})).toBeUndefined();
  });
});

describe('FieldFrame', () => {
  it('shows the error instead of the note', () => {
    render(
      <FieldFrame id="f" label="Base URL" required error="Enter a full URL." note={{tone: FIELD_NOTE_TONE.SUCCESS, text: 'Reachable.'}}>
        <input id="f" />
      </FieldFrame>
    );
    expect(screen.getByText('Enter a full URL.')).toBeTruthy();
    expect(screen.queryByText('Reachable.')).toBeNull();
  });

  it('keeps a hidden label as the control name', () => {
    render(
      <FieldFrame id="f" label="Location code" required={false} hideLabel>
        <input id="f" />
      </FieldFrame>
    );
    expect(screen.getByRole('textbox', {name: 'Location code'})).toBeTruthy();
  });
});

describe('GroupFrame', () => {
  it('names the group by its legend', () => {
    render(
      <GroupFrame id="g" legend="Measures" required={false}>
        <input type="checkbox" aria-label="Hypoglycemia" />
      </GroupFrame>
    );
    expect(screen.getByRole('group', {name: 'Measures'})).toBeTruthy();
  });

  it('describes the group by its hint and note', () => {
    render(
      <GroupFrame id="g" legend="Measures" required hint="Choose at least one." note={{tone: FIELD_NOTE_TONE.WARNING, text: 'One is not live yet.'}}>
        <input type="checkbox" aria-label="Hypoglycemia" />
      </GroupFrame>
    );
    const ids = (screen.getByRole('group', {name: /Measures/}).getAttribute('aria-describedby') ?? '').split(' ');
    expect(ids.map(id => document.getElementById(id)?.textContent)).toEqual(['Choose at least one.', 'One is not live yet.']);
  });
});
