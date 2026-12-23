import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {TaskRail} from './TaskRail';
import type {TaskRailProps} from './TaskRail';
import {TASK_STATUS} from '../shared/appConstants';

const PROPS: TaskRailProps = {
  ariaLabel: 'Onboarding tasks',
  currentTaskId: 'facility',
  progress: {title: 'Your progress', complete: 1, total: 3, label: 'tasks complete', summary: '1 in progress'},
  collapsed: false,
  onCollapsedChange: vi.fn(),
  collapseLabel: 'Collapse the task list',
  expandLabel: 'Expand the task list',
  onSelect: vi.fn(),
  groups: [
    {
      id: 'step-1',
      number: 1,
      title: 'Step 1 · Facility Details and Connections',
      countLabel: '1/2',
      tasks: [
        {id: 'facility', label: 'Facility Details', status: TASK_STATUS.DONE, statusLabel: 'Complete'},
        {id: 'server', label: 'Set Up Server Connection', status: TASK_STATUS.PROGRESS, statusLabel: 'In progress'}
      ]
    },
    {
      id: 'step-2',
      number: 2,
      title: 'Step 2 · Mapping',
      countLabel: '0/1',
      tasks: [{id: 'hsloc', label: 'Map Location Codes', status: TASK_STATUS.LOCKED, statusLabel: 'Needs step 1'}]
    }
  ]
};

describe('TaskRail', () => {
  it('is named navigation that marks the current task', () => {
    render(<TaskRail {...PROPS} />);
    expect(screen.getByRole('navigation', {name: 'Onboarding tasks'})).toBeTruthy();
    expect(screen.getByRole('button', {name: /Facility Details/}).getAttribute('aria-current')).toBe('page');
    expect(screen.getByRole('list', {name: 'Step 1 · Facility Details and Connections'})).toBeTruthy();
  });

  it('heads its progress strip "Your progress" above the count of tasks complete', () => {
    render(<TaskRail {...PROPS} />);
    const title = screen.getByText('Your progress');
    expect(title.compareDocumentPosition(screen.getByText('tasks complete')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('moves to an open task but not a locked one', async () => {
    const user = userEvent.setup();
    const onSelect = vi.fn();
    render(<TaskRail {...PROPS} onSelect={onSelect} />);

    await user.click(screen.getByRole('button', {name: /Set Up Server Connection/}));
    await user.click(screen.getByRole('button', {name: /Map Location Codes/}));
    expect(onSelect).toHaveBeenCalledTimes(1);
    expect(onSelect).toHaveBeenCalledWith('server');
  });

  it('collapses to icons and keeps every task named', async () => {
    const user = userEvent.setup();
    const onCollapsedChange = vi.fn();
    const {rerender} = render(<TaskRail {...PROPS} onCollapsedChange={onCollapsedChange} />);

    await user.click(screen.getByRole('button', {name: 'Collapse the task list'}));
    expect(onCollapsedChange).toHaveBeenCalledWith(true);

    rerender(<TaskRail {...PROPS} collapsed onCollapsedChange={onCollapsedChange} />);
    expect(screen.getByRole('button', {name: 'Expand the task list'}).getAttribute('aria-expanded')).toBe('false');
    expect(screen.getByRole('button', {name: /Facility Details Complete/})).toBeTruthy();
  });

  it('says why a step is locked, and keeps a locked task\'s state for screen readers only', () => {
    const groups = PROPS.groups.map(group => (group.id === 'step-2' ? {...group, lockedReason: 'Opens when Step 1 is complete'} : group));
    render(<TaskRail {...PROPS} groups={groups} />);
    expect(screen.getByText('Opens when Step 1 is complete')).toBeTruthy();
    expect(screen.getByText('Needs step 1').className).toBe('nhsn-link__visually-hidden');
    expect(screen.getByRole('button', {name: 'Map Location Codes Needs step 1'})).toBeTruthy();
  });
});
