import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {useState} from 'react';
import {describe, expect, it} from 'vitest';
import {Tabs} from './Tabs';

const TABS = [
  {id: 'a', label: 'First', count: 4},
  {id: 'b', label: 'Second'},
  {id: 'c', label: 'Third', count: 0}
];

function Harness() {
  const [active, setActive] = useState('a');
  return (
    <Tabs ariaLabel="Lists" tabs={TABS} activeTab={active} onTabChange={setActive}>
      <p>Showing {active}</p>
    </Tabs>
  );
}

describe('Tabs', () => {
  it('names the tab list, marks the active tab and shows its panel', () => {
    render(<Harness />);

    expect(screen.getByRole('tablist', {name: 'Lists'})).toBeTruthy();
    expect(screen.getByRole('tab', {name: 'First 4', selected: true})).toBeTruthy();
    expect(screen.getByRole('tabpanel', {name: 'First 4'}).textContent).toBe('Showing a');
  });

  it('shows a count only when the tab has one, and keeps a zero', () => {
    render(<Harness />);

    expect(screen.getByRole('tab', {name: 'Second'})).toBeTruthy();
    expect(screen.getByRole('tab', {name: 'Third 0'})).toBeTruthy();
  });

  it('changes tab on click', async () => {
    const user = userEvent.setup();
    render(<Harness />);

    await user.click(screen.getByRole('tab', {name: 'Second'}));

    expect(screen.getByRole('tab', {name: 'Second', selected: true})).toBeTruthy();
    expect(screen.getByText('Showing b')).toBeTruthy();
  });

  it('moves with the arrow, Home and End keys and wraps around', async () => {
    const user = userEvent.setup();
    render(<Harness />);
    screen.getByRole('tab', {name: 'First 4'}).focus();

    await user.keyboard('{ArrowLeft}');
    expect(screen.getByRole('tab', {name: 'Third 0', selected: true})).toBeTruthy();
    await user.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', {name: 'First 4', selected: true})).toBeTruthy();
    await user.keyboard('{End}');
    expect(screen.getByRole('tab', {name: 'Third 0', selected: true})).toBeTruthy();
    await user.keyboard('{Home}');
    expect(screen.getByRole('tab', {name: 'First 4', selected: true})).toBeTruthy();
  });

  it('moves with Up and Down when the tabs are vertical', async () => {
    const user = userEvent.setup();
    render(
      <Tabs ariaLabel="Lists" orientation="vertical" tabs={TABS} activeTab="a" onTabChange={() => undefined}>
        <p>Panel</p>
      </Tabs>
    );

    expect(screen.getByRole('tablist').getAttribute('aria-orientation')).toBe('vertical');
    screen.getByRole('tab', {name: 'First 4'}).focus();
    await user.keyboard('{ArrowDown}');

    expect(document.activeElement).toBe(screen.getByRole('tab', {name: 'Second'}));
  });

  it('keeps only the active tab in the tab order', () => {
    render(<Harness />);

    expect(screen.getByRole('tab', {name: 'Second'}).getAttribute('tabindex')).toBe('-1');
    expect(screen.getByRole('tab', {name: 'First 4'}).getAttribute('tabindex')).toBe('0');
  });
});
