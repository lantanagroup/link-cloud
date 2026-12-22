import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {StepCard} from './StepCard';
import {TASK_STATUS} from '../shared/appConstants';

const TASKS = [
  {id: 'facility', label: 'Facility Details', status: TASK_STATUS.DONE, statusLabel: 'Complete'},
  {id: 'server', label: 'Set Up Server Connection', status: TASK_STATUS.LOCKED, statusLabel: 'Needs Facility Details'}
];

describe('StepCard', () => {
  it('is an article named by its title, each task described by its state', () => {
    render(<StepCard stepLabel="STEP 1" title="Facility Details and Connections" countLabel="1 of 2 complete" tasks={TASKS} onTaskSelect={vi.fn()} />);
    expect(screen.getByRole('article', {name: 'Facility Details and Connections'})).toBeTruthy();
    const task = screen.getByRole('button', {name: 'Facility Details'});
    expect(document.getElementById(task.getAttribute('aria-describedby') ?? '')?.textContent).toBe('Complete');
  });

  it('opens an available task but not a locked one', async () => {
    const user = userEvent.setup();
    const onTaskSelect = vi.fn();
    render(<StepCard stepLabel="STEP 1" title="Facility Details and Connections" countLabel="1 of 2 complete" tasks={TASKS} onTaskSelect={onTaskSelect} />);

    await user.click(screen.getByRole('button', {name: 'Facility Details'}));
    await user.click(screen.getByRole('button', {name: 'Set Up Server Connection'}));
    expect(onTaskSelect).toHaveBeenCalledTimes(1);
    expect(onTaskSelect).toHaveBeenCalledWith('facility');
    expect(screen.getByRole('button', {name: 'Set Up Server Connection'}).getAttribute('aria-disabled')).toBe('true');
  });

  it('locks every task in a locked step', async () => {
    const user = userEvent.setup();
    const onTaskSelect = vi.fn();
    render(<StepCard stepLabel="STEP 3" title="Testing" countLabel="0 of 1 complete" locked tasks={[TASKS[0]]} onTaskSelect={onTaskSelect} />);
    await user.click(screen.getByRole('button', {name: 'Facility Details'}));
    expect(onTaskSelect).not.toHaveBeenCalled();
  });

  it('reads out each task\'s state and shows its description beneath', () => {
    render(
      <StepCard
        stepLabel="STEP 1"
        title="Facility Details and Connections"
        countLabel="0 of 1"
        tasks={[{...TASKS[0], status: TASK_STATUS.NONE, statusLabel: 'Not started', description: 'Facility and time zone'}]}
        onTaskSelect={vi.fn()}
      />
    );
    const ids = (screen.getByRole('button', {name: 'Facility Details'}).getAttribute('aria-describedby') ?? '').split(' ');
    expect(ids.map(id => document.getElementById(id)?.textContent)).toEqual(['Not started', 'Facility and time zone']);
  });

  it('says why a locked step is locked', () => {
    render(<StepCard stepLabel="STEP 2" title="Mapping" countLabel="Locked" locked lockedReason="Opens when Step 1 is complete" tasks={[TASKS[1]]} onTaskSelect={vi.fn()} />);
    expect(screen.getByText('Opens when Step 1 is complete')).toBeTruthy();
    expect(screen.getByText('Locked')).toBeTruthy();
  });

  it('gives no reason while the step is open', () => {
    render(<StepCard stepLabel="STEP 2" title="Mapping" countLabel="0 of 1" lockedReason="Opens when Step 1 is complete" tasks={[TASKS[1]]} onTaskSelect={vi.fn()} />);
    expect(screen.queryByText('Opens when Step 1 is complete')).toBeNull();
  });
});
