import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import bundledOnboarding from '../localization/bundled/onboarding.json';
import {TaskFooterHost, TaskFooterProvider, useTaskFooter, type TaskFooterHandlers, type TaskFooterSnapshot} from './TaskFooterHost';

const SNAPSHOT: TaskFooterSnapshot = {
  previousLabel: 'Previous',
  nextLabel: 'Next',
  nextDisabled: false,
  remaining: 0,
  pendingLabel: null,
  edited: false,
  doneLabel: null
};

function Page({snapshot, handlers}: {snapshot: TaskFooterSnapshot; handlers: TaskFooterHandlers}) {
  useTaskFooter(snapshot, handlers);
  return null;
}

function handlers(): TaskFooterHandlers {
  return {onPrevious: vi.fn(), onNext: vi.fn(), onShowIssues: vi.fn()};
}

function renderFooter(snapshot: TaskFooterSnapshot | null, pageHandlers = handlers()) {
  const view = render(
    <TaskFooterProvider>
      {snapshot && <Page snapshot={snapshot} handlers={pageHandlers} />}
      <TaskFooterHost />
    </TaskFooterProvider>
  );
  return {...view, pageHandlers};
}

describe('TaskFooterHost', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('shows nothing on a page that declares no footer', () => {
    renderFooter(null);

    expect(screen.queryByRole('contentinfo')).toBeNull();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('runs the page handlers from Previous and Next', async () => {
    const user = userEvent.setup();
    const {pageHandlers} = renderFooter(SNAPSHOT);

    await user.click(screen.getByRole('button', {name: 'Previous'}));
    await user.click(screen.getByRole('button', {name: 'Next'}));

    expect(pageHandlers.onPrevious).toHaveBeenCalledTimes(1);
    expect(pageHandlers.onNext).toHaveBeenCalledTimes(1);
  });

  it('names the one item left, locks Previous and marks the footer busy while the page saves', () => {
    renderFooter({...SNAPSHOT, remaining: 1, remainingDetail: 'Select a time zone', previousDisabled: true, busy: true});

    expect(screen.getByText(/1 required item left/).textContent).toBe('1 required item left: Select a time zone');
    expect((screen.getByRole('button', {name: 'Previous'}) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByRole('contentinfo').getAttribute('aria-busy')).toBe('true');
  });

  it('locks Previous and Next during a conflict, and says why', () => {
    renderFooter({...SNAPSHOT, locked: true});

    for (const name of ['Previous', 'Next']) {
      const button = screen.getByRole('button', {name});
      expect(button.closest('[inert]')).toBeTruthy();
      expect(button.closest('[title]')?.getAttribute('title')).toBe('Reload the task to continue editing.');
    }
  });

  it('leaves the footer usable when it is not locked', () => {
    renderFooter(SNAPSHOT);

    expect(screen.getByRole('button', {name: 'Next'}).closest('[inert], [title]')).toBeNull();
  });

  it('counts what is left, points Next at it and offers Show me', async () => {
    const user = userEvent.setup();
    const {pageHandlers} = renderFooter({...SNAPSHOT, remaining: 1});

    expect(screen.getByText('1 required item left')).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Next'}).getAttribute('aria-describedby')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Show me'}));

    expect(pageHandlers.onShowIssues).toHaveBeenCalledTimes(1);
  });

  it('offers the next missing item once Show me is pressed and more than one is left', async () => {
    const user = userEvent.setup();
    renderFooter({...SNAPSHOT, remaining: 3});

    expect(screen.getByText('3 required items left')).toBeTruthy();
    await user.click(screen.getByRole('button', {name: 'Show me'}));

    expect(screen.getByRole('button', {name: 'Next missing item'})).toBeTruthy();
  });

  it('shows the done label once nothing is left, and holds a disabled Next', () => {
    renderFooter({...SNAPSHOT, nextDisabled: true, doneLabel: 'All saved'});

    expect(screen.getByText('All saved')).toBeTruthy();
    expect((screen.getByRole('button', {name: 'Next'}) as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows Edited in place of the done label', () => {
    renderFooter({...SNAPSHOT, edited: true, doneLabel: 'Task complete'});

    expect(screen.getByText('Edited')).toBeTruthy();
    expect(screen.queryByText('Task complete')).toBeNull();
  });

  it('shows what is left before Edited or done: the fields first, then the pending action', () => {
    const {unmount} = renderFooter({...SNAPSHOT, remaining: 2, pendingLabel: 'Run the test', edited: true, doneLabel: 'Task complete'});
    expect(screen.getByText('2 required items left')).toBeTruthy();
    expect(screen.queryByText('Run the test')).toBeNull();
    expect(screen.queryByText('Edited')).toBeNull();
    unmount();

    renderFooter({...SNAPSHOT, pendingLabel: 'Run the test', edited: true, doneLabel: 'Task complete'});
    expect(screen.getByText('Run the test')).toBeTruthy();
    expect(screen.queryByText('Edited')).toBeNull();
    expect(screen.queryByText('Task complete')).toBeNull();
  });

  it('removes the footer when the page unmounts', () => {
    const {rerender} = renderFooter(SNAPSHOT);
    expect(screen.getByRole('button', {name: 'Next'})).toBeTruthy();

    rerender(
      <TaskFooterProvider>
        <TaskFooterHost />
      </TaskFooterProvider>
    );

    expect(screen.queryByRole('button', {name: 'Next'})).toBeNull();
  });

  it('reads the latest handlers at click time', async () => {
    const user = userEvent.setup();
    const first = handlers();
    const second = handlers();
    const {rerender} = renderFooter(SNAPSHOT, first);

    rerender(
      <TaskFooterProvider>
        <Page snapshot={SNAPSHOT} handlers={second} />
        <TaskFooterHost />
      </TaskFooterProvider>
    );
    await user.click(screen.getByRole('button', {name: 'Next'}));

    expect(first.onNext).not.toHaveBeenCalled();
    expect(second.onNext).toHaveBeenCalledTimes(1);
  });
});
