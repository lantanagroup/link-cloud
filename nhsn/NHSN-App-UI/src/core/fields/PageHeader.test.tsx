import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {PageHeader} from './PageHeader';
import {TASK_STATUS} from '../shared/appConstants';

describe('PageHeader', () => {
  it('is the page heading with its state', () => {
    render(<PageHeader title="Facility Details" status={{status: TASK_STATUS.DONE, label: 'Complete'}} />);
    expect(screen.getByRole('heading', {level: 1, name: 'Facility Details'})).toBeTruthy();
    expect(screen.getByText('Complete')).toBeTruthy();
  });

  it('marks the current page in its breadcrumb', () => {
    render(
      <PageHeader
        title="Configuration summary"
        crumbs={{ariaLabel: 'Breadcrumb', items: [{label: 'Home', onClick: vi.fn()}, {label: 'Configuration summary'}]}}
      />
    );
    const nav = screen.getByRole('navigation', {name: 'Breadcrumb'});
    expect(nav.querySelector('[aria-current="page"]')?.textContent).toBe('Configuration summary');
    expect(screen.getByRole('button', {name: 'Home'})).toBeTruthy();
  });

  it('shows a note under the description', () => {
    render(<PageHeader title="Configuration summary" description="Riverside, Epic." note="Everything entered so far." />);
    const description = screen.getByText('Riverside, Epic.');
    expect(description.nextElementSibling?.textContent).toBe('Everything entered so far.');
  });

  it('shows its children in the row of "What finishes this task", before the toggle', () => {
    render(
      <PageHeader title="Facility Details" finish={{label: 'What finishes this task', content: <p>Done.</p>}} experts={<span>You</span>} />
    );

    const tag = screen.getByText('You');
    const toggle = screen.getByRole('button', {name: 'What finishes this task'});
    expect(tag.compareDocumentPosition(toggle) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(tag.parentElement).toBe(toggle.parentElement);
  });

  it('opens and closes "What finishes this task"', async () => {
    const user = userEvent.setup();
    render(<PageHeader title="Facility Details" finish={{label: 'What finishes this task', content: <p>Done when the time zone is set.</p>}} />);
    const toggle = screen.getByRole('button', {name: 'What finishes this task'});
    const body = screen.getByText('Done when the time zone is set.').parentElement as HTMLElement;
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(body.hidden).toBe(true);

    await user.click(toggle);
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(toggle.getAttribute('aria-controls')).toBe(body.id);
    expect(body.hidden).toBe(false);
  });

  it('shows the worksheet actions beside the overline, after it in reading order', () => {
    render(
      <PageHeader
        title="Map Location Codes"
        overline="Step 2 · Mapping and Configuration"
        worksheetActions={<button type="button">Download worksheet</button>}
      />
    );
    const overline = screen.getByText('Step 2 · Mapping and Configuration');
    const download = screen.getByRole('button', {name: 'Download worksheet'});
    expect(overline.compareDocumentPosition(download) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(download.compareDocumentPosition(screen.getByRole('heading', {level: 1})) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('places the aside after the title and description in reading order', () => {
    render(<PageHeader title="Onboarding Dashboard" description="Three steps." aside={<p>8/9 tasks complete</p>} />);
    const description = screen.getByText('Three steps.');
    expect(screen.getByRole('heading', {level: 1, name: 'Onboarding Dashboard'})).toBeTruthy();
    expect(description.compareDocumentPosition(screen.getByText('8/9 tasks complete')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });
});
