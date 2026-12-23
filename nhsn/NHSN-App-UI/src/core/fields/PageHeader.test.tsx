import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {PageHeader} from './PageHeader';
import {TASK_STATUS} from '../shared/appConstants';

describe('PageHeader', () => {
  it('is the page heading with its state, back link and context', async () => {
    const user = userEvent.setup();
    const onBack = vi.fn();
    const onChangeEhr = vi.fn();
    render(
      <PageHeader
        title="Facility Details"
        back={{label: 'Onboarding dashboard', onClick: onBack}}
        context={[
          {label: 'Facility', value: 'Riverside Regional'},
          {label: 'EHR', value: 'Epic', change: {label: 'Change EHR system', onClick: onChangeEhr}}
        ]}
        savedLabel="Saved 09:44"
        status={{status: TASK_STATUS.DONE, label: 'Complete'}}
      />
    );

    expect(screen.getByRole('heading', {level: 1, name: 'Facility Details'})).toBeTruthy();
    expect(screen.getByText('Complete')).toBeTruthy();
    expect(screen.getByText('Saved 09:44')).toBeTruthy();
    await user.click(screen.getByRole('button', {name: 'Onboarding dashboard'}));
    await user.click(screen.getByRole('button', {name: 'Change EHR system'}));
    expect(onBack).toHaveBeenCalledTimes(1);
    expect(onChangeEhr).toHaveBeenCalledTimes(1);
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

  it('shows its children in the row of "What finishes this task", before the toggle', () => {
    render(
      <PageHeader title="Facility Details" finish={{label: 'What finishes this task', content: <p>Done.</p>}}>
        <span>You</span>
      </PageHeader>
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
