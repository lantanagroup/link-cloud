import type * as C from '../../core/api/contracts';
import {connectionKey} from '../../core/onboarding/steps/server/connection';
import {validateServer} from '../../core/onboarding/steps/server/validate';
import {TASK_COMPLETE, TASK_IN_PROGRESS} from '../../core/shared/appConstants';
import {isCheckComplete} from '../../core/onboarding/tasks/taskCheck';

export interface MockConnectionTest {
  success: boolean;
  testedOn: string;
  valuesKey: string;
}

/** The one BFF completion rule this mock repeats. */
export function mockServerStatus(values: C.ServerTaskValues, test: MockConnectionTest | undefined): Extract<C.TaskDisplayStatus, 'InProgress' | 'Complete'> {
  const tested = test?.success === true && test.valuesKey === connectionKey(values);
  return tested && isCheckComplete(validateServer(values)) ? TASK_COMPLETE : TASK_IN_PROGRESS;
}

export function mockServerEvidence(values: C.ServerTaskValues, test: MockConnectionTest | undefined): C.TaskEvidence {
  return test
    ? {connectionTest: {success: test.success, testedOn: test.testedOn, isCurrent: test.valuesKey === connectionKey(values)}}
    : {};
}
