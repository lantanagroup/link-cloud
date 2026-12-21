import { confirmLeavingRubricEditV2, LeaveConfirmable } from './leave.guard';

describe('confirmLeavingRubricEditV2', () => {
  const call = (page: LeaveConfirmable) =>
    (confirmLeavingRubricEditV2 as (page: LeaveConfirmable) => boolean | Promise<boolean>)(page);

  it('asks the page whether it can be left', async () => {
    expect(call({ canLeave: () => true })).toBeTrue();
    expect(await call({ canLeave: () => Promise.resolve(false) })).toBeFalse();
  });
});
