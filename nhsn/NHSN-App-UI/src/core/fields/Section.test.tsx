import {render, screen} from '@testing-library/react';
import {describe, expect, it} from 'vitest';
import {Section} from './Section';

describe('Section', () => {
  it('marks a required heading with the asterisk', () => {
    render(
      <Section title="Frequency" required>
        <p>Fields</p>
      </Section>
    );

    expect(screen.getByRole('heading', {name: /Frequency/}).querySelector('.nhsn-link__ds-required')).toBeTruthy();
  });

  it('is a region named by its level-2 heading, with its action and content', () => {
    render(
      <Section title="Location mappings" description="Map each care area to a CDC location." action={<button type="button">View HSLOC Reference Table</button>}>
        <p>Fields</p>
      </Section>
    );
    expect(screen.getByRole('region', {name: 'Location mappings'})).toBeTruthy();
    expect(screen.getByRole('heading', {level: 2, name: 'Location mappings'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'View HSLOC Reference Table'})).toBeTruthy();
    expect(screen.getByText('Fields')).toBeTruthy();
  });
});
