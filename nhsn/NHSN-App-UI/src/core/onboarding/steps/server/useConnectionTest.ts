import {useEffect, useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {SERVER_TASK, TASK_COMPLETE} from '../../../shared/appConstants';
import {useReadTaskEvidence} from '../../tasks/TaskPage';
import type {TaskForm} from '../../tasks/useTaskForm';
import {connectionKey, initialOutcome} from './connection';
import {CANCEL_RECHECK_MS} from './constants';
import type {ConnectionOutcome, ConnectionTestRun, ServerStepProps} from './types';

/** A cancel can reach the BFF after it has recorded the test, so the recorded test is read back and wins over "cancelled". */
export function useConnectionTest(task: ServerStepProps['task'], form: TaskForm<typeof SERVER_TASK>) {
  const {t} = useTranslation('onboarding');
  const client = useApiClient();
  const readTask = useReadTaskEvidence(SERVER_TASK);
  const {notifySuccess, notifyInfo} = useNotifications();
  const [testing, setTesting] = useState(false);
  const [cancelled, setCancelled] = useState(false);
  const [cancelledTooLate, setCancelledTooLate] = useState(false);
  const [lastTest, setLastTest] = useState<ConnectionOutcome | null>(() => initialOutcome(task));
  const testRun = useRef<ConnectionTestRun | null>(null);
  const cancelledRun = useRef<ConnectionTestRun | null>(null);
  const knownTestedOn = useRef<string | null | undefined>(task.evidence.connectionTest?.testedOn ?? null);
  const mounted = useRef(true);

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const {values} = form;
  const key = connectionKey(values);
  const outcome = lastTest?.valuesKey === key ? lastTest : null;
  const testPassed = outcome?.success === true;

  const showTooLate = () => {
    setCancelledTooLate(true);
    notifyInfo(t('server.test.tooLateToast'));
  };

  const showRecordedTest = async (run: ConnectionTestRun, savedSinceCancel: boolean): Promise<void> => {
    const saved = await readTask();
    if (!mounted.current || cancelledRun.current !== run) {
      return;
    }
    const test = saved.evidence.connectionTest;
    const known = knownTestedOn.current;
    knownTestedOn.current = test?.testedOn ?? null;
    if (!test?.isCurrent) {
      return;
    }
    const versionMoved = savedSinceCancel || saved.rowVersion !== run.sentVersion;
    const differs = known === undefined ? !savedSinceCancel || test.success !== outcome?.success : test.testedOn !== known;
    if (!versionMoved || !differs) {
      return;
    }
    cancelledRun.current = null;
    run.tooLate = true;
    setLastTest(initialOutcome(saved));
    setCancelled(false);
    showTooLate();
    if (test.success && saved.status !== TASK_COMPLETE) {
      await form.autosave.saveNow({force: true});
    }
  };

  const finishCancel = async (run: ConnectionTestRun) => {
    setCancelled(!testPassed);
    if (run.sentVersion !== undefined) {
      cancelledRun.current = run;
      const firstReadFailed = await showRecordedTest(run, false).then(() => false, () => true);
      if (!run.tooLate) {
        await new Promise(resolve => window.setTimeout(resolve, CANCEL_RECHECK_MS));
        await showRecordedTest(run, firstReadFailed).catch(() => undefined);
      }
    }
    if (mounted.current && !run.tooLate && testRun.current === run) {
      notifySuccess(t(testPassed ? 'server.test.retestCancelledToast' : 'server.test.cancelledToast'));
    }
  };

  /** A save only goes through once the cancelled test has ended, so what is recorded by then is final. */
  const checkAfterSave = async () => {
    const run = cancelledRun.current;
    if (!run) {
      return;
    }
    try {
      await showRecordedTest(run, true);
      if (cancelledRun.current === run) {
        cancelledRun.current = null;
      }
    } catch {
      // The next save checks again.
    }
  };

  const runTest = async () => {
    const controller = new AbortController();
    const run: ConnectionTestRun = {controller};
    testRun.current = run;
    cancelledRun.current = null;
    setTesting(true);
    setCancelled(false);
    setCancelledTooLate(false);
    const tested = () => ({valuesKey: key, url: values.fhirServerBaseUrl, testedOn: new Date().toISOString()});
    try {
      const response = await form.autosave.runEvidenceAction(rowVersion => {
        controller.signal.throwIfAborted();
        run.sentVersion = rowVersion;
        return client.testServerConnection(rowVersion, controller.signal);
      });
      if (response) {
        const {success, messageKey, detail} = response.result;
        knownTestedOn.current = undefined;
        setLastTest({...tested(), success, messageKey, detail});
        if (controller.signal.aborted) {
          showTooLate();
        } else if (success) {
          notifySuccess(t('server.test.passedToast'));
        } else {
          notifyInfo(t('server.test.failedToast'));
        }
      }
    } catch {
      if (controller.signal.aborted) {
        void finishCancel(run);
      } else {
        setLastTest({...tested(), success: false, requestFailed: true});
        notifyInfo(t('server.test.failedToast'));
      }
    } finally {
      setTesting(false);
    }
  };

  return {key, lastTest, outcome, testPassed, testing, cancelled, cancelledTooLate, runTest, cancelTest: () => testRun.current?.controller.abort(), checkAfterSave};
}
