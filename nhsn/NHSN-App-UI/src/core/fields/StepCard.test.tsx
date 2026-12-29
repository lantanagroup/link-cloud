import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {StepCard} from './StepCard';
import {ICON_NAME, TASK_STATUS} from '../shared/appConstants';

const TASKS = [
  {id: 'facility', label: 'Facility Details', linkLabel: 'Facility Details, Complete', status: TASK_STATUS.DONE},
  {id: 'server', label: 'Set Up Server Connection', linkLabel: 'Set Up Server Connection, Locked', status: TASK_STATUS.LOCKED}
];

describe('StepCard', () => {
  it('is an article named by its title, its tasks an ordered list each named with its state', () => {
    render(<StepCard stepLabel="STEP 1" title="Facility Details and Connections" countLabel="1 of 2" tasks={TASKS} onTaskSelect={vi.fn()} />);
    expect(screen.getByRole('article', {name: 'Facility Details and Connections'})).toBeTruthy();
    const list = screen.getByRole('list', {name: 'Facility Details and Connections'});
    expect(list.tagName).toBe('OL');
    expect(screen.getByRole('button', {name: 'Facility Details, Complete'}).textContent).toBe('Facility Details');
  });

  it('shows its tasks as plain text, still named with their state, when read only', () => {
    render(<StepCard stepLabel="STEP 1" title="Facility Details and Connections" countLabel="1 of 2" readOnly tasks={TASKS} onTaskSelect={vi.fn()} />);
    expect(screen.queryByRole('button')).toBeNull();
    expect(screen.getByText('Facility Details, Complete')).toBeTruthy();
  });

  it('opens an available task but not a locked one, and reports the locked one', async () => {
    const user = userEvent.setup();
    const onTaskSelect = vi.fn();
    const onLockedTaskSelect = vi.fn();
    render(
      <StepCard
        stepLabel="STEP 1"
        title="Facility Details and Connections"
        countLabel="1 of 2"
        tasks={TASKS}
        onTaskSelect={onTaskSelect}
        onLockedTaskSelect={onLockedTaskSelect}
      />
    );

    await user.click(screen.getByRole('button', {name: 'Facility Details, Complete'}));
    await user.click(screen.getByRole('button', {name: 'Set Up Server Connection, Locked'}));
    expect(onTaskSelect).toHaveBeenCalledTimes(1);
    expect(onTaskSelect).toHaveBeenCalledWith('facility');
    expect(onLockedTaskSelect).toHaveBeenCalledWith('server');
    expect(screen.getByRole('button', {name: 'Set Up Server Connection, Locked'}).getAttribute('aria-disabled')).toBe('true');
  });

  it('locks every task in a locked step', async () => {
    const user = userEvent.setup();
    const onTaskSelect = vi.fn();
    render(<StepCard stepLabel="STEP 3" title="Testing" countLabel="0 of 1" locked tasks={[TASKS[0]]} onTaskSelect={onTaskSelect} />);
    await user.click(screen.getByRole('button', {name: 'Facility Details, Complete'}));
    expect(onTaskSelect).not.toHaveBeenCalled();
  });

  it('shows a task\'s description beneath its name and describes the link with it', () => {
    render(
      <StepCard
        stepLabel="STEP 1"
        title="Facility Details and Connections"
        countLabel="0 of 1"
        tasks={[{...TASKS[1], description: 'Requires: Enter Facility Details'}]}
        onTaskSelect={vi.fn()}
      />
    );
    const link = screen.getByRole('button', {name: 'Set Up Server Connection, Locked'});
    expect(document.getElementById(link.getAttribute('aria-describedby') ?? '')?.textContent).toBe('Requires: Enter Facility Details');
  });

  it('names each expert on a task, and dims them while the task is not available', () => {
    const support = [{id: 'it', icon: ICON_NAME.INFO, label: 'Needs IT/EHR technical staff'}];
    render(
      <StepCard
        stepLabel="STEP 1"
        title="Facility Details and Connections"
        countLabel="1 of 2"
        tasks={[{...TASKS[0], support}, {...TASKS[1], support}]}
        onTaskSelect={vi.fn()}
      />
    );
    const [open, locked] = screen.getAllByRole('listitem');
    expect(open.textContent).toContain('Needs IT/EHR technical staff');
    expect(open.className).not.toContain('nhsn-link__ds-step-card-task--unavailable');
    expect(locked.className).toContain('nhsn-link__ds-step-card-task--unavailable');
  });

  it('gives the full step title and task names on hover, read only or not', () => {
    const props = {stepLabel: 'STEP 1', title: 'Facility Details and Connections', countLabel: '1 of 2', tasks: TASKS, onTaskSelect: vi.fn()};
    const {rerender} = render(<StepCard {...props} />);
    expect(screen.getByTitle('Facility Details and Connections').tagName).toBe('H2');
    expect(screen.getByTitle('Set Up Server Connection').textContent).toBe('Set Up Server Connection');
    rerender(<StepCard {...props} readOnly />);
    expect(screen.getByTitle('Set Up Server Connection').textContent).toBe('Set Up Server Connection');
  });

  it('says why a locked step is locked', () => {
    render(<StepCard stepLabel="STEP 2" title="Mapping" countLabel="Locked" locked lockedReason="Opens when Step 1 is complete" tasks={[TASKS[1]]} onTaskSelect={vi.fn()} />);
    expect(screen.getByText('Opens when Step 1 is complete')).toBeTruthy();
    expect(screen.getByText('Locked')).toBeTruthy();
  });

  it('marks the count of a finished step with a check, and an unfinished one with nothing', () => {
    const {container, rerender} = render(<StepCard stepLabel="STEP 1" title="Facility" countLabel="1 of 2" tasks={TASKS} onTaskSelect={vi.fn()} />);
    expect(container.querySelector('.nhsn-link__ds-chip svg')).toBeNull();
    rerender(<StepCard stepLabel="STEP 1" title="Facility" countLabel="2 of 2" complete tasks={TASKS} onTaskSelect={vi.fn()} />);
    expect(container.querySelector('.nhsn-link__ds-chip svg')).not.toBeNull();
  });

  it('gives no reason while the step is open', () => {
    render(<StepCard stepLabel="STEP 2" title="Mapping" countLabel="0 of 1" lockedReason="Opens when Step 1 is complete" tasks={[TASKS[1]]} onTaskSelect={vi.fn()} />);
    expect(screen.queryByText('Opens when Step 1 is complete')).toBeNull();
  });
});
