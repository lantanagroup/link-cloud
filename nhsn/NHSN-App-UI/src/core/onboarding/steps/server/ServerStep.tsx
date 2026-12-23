import {useEffect, useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {OnboardingTaskState, ServerTaskValues} from '../../../api/contracts';
import {useTaskFooter} from '../../TaskFooterHost';
import {Alert, Button, Chip, Link, PageHeader, Section, TextField, Tooltip} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {ROUTE_ID, type RouteId} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {
  ALERT_TONE,
  CHIP_TONE,
  ICON_NAME,
  LINK_VARIANT,
  SHOW_ISSUE_SCROLL,
  BUTTON_SIZE,
  BUTTON_VARIANT,
  TASK_COMPLETE,
  SERVER_TASK
} from '../../../shared/appConstants';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {isCheckComplete} from '../../tasks/taskCheck';
import {useSessionState, useTaskForm} from '../../tasks/useTaskForm';
import {useRevertTask} from '../../tasks/TaskPage';
import {EditingBanner} from '../../tasks/EditingBanner';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {AcquisitionSection} from './AcquisitionSection';
import {
  headerStatus,
  LAG_DRAFT_KEY_PREFIX,
  LAG_PARTS,
  lagPartPath,
  SERVER_DEPENDENTS,
  SERVER_FIELD,
  SERVER_STEP,
  serverErrorMessage
} from './constants';
import {ConnectionTestSection} from './ConnectionTestSection';
import {changedFields, connectionKey, initialOutcome, recheckReason} from './connection';
import {lagScreenErrors} from './lag';
import type {ConnectionOutcome, LagDraft, ServerStepProps} from './types';
import './ServerStep.css';

export function ServerStep({facilityId, header, task, onSaved, onMoreInHelp, onDownloadWorksheet, onUploadWorksheet}: ServerStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const client = useApiClient();
  const {notifySuccess, notifyError, notifyInfo, dismissActions} = useNotifications();
  const revertTask = useRevertTask(SERVER_TASK);
  const [expertsOpen, setExpertsOpen] = useState(false);
  const [taskStatus, setTaskStatus] = useState(task.status);
  const [completedValues, setCompletedValues] = useState(() => (task.status === TASK_COMPLETE ? task.values : null));

  const handleSaved = (tasks: OnboardingTaskState[]) => {
    const saved = tasks.find(state => state.key === SERVER_TASK);
    if (saved) {
      setTaskStatus(saved.status);
      if (saved.status === TASK_COMPLETE) {
        setCompletedValues(current => current ?? form.autosave.savedValues());
      }
    }
    onSaved(tasks);
  };

  const [lagDraft, setLagDraft] = useSessionState<LagDraft>(`${LAG_DRAFT_KEY_PREFIX}${facilityId}`, {});
  const errorMessage = (path: string, code: string) => {
    const message = serverErrorMessage(path, code);
    return message && t(message.key, message.values);
  };

  const form = useTaskForm({
    facilityId,
    task: SERVER_TASK,
    initialValues: task.values,
    rowVersion: task.rowVersion,
    onSaved: handleSaved,
    screenErrors: lagScreenErrors(lagDraft),
    errorMessage
  });
  const [testing, setTesting] = useState(false);
  const [cancelled, setCancelled] = useState(false);
  const testRun = useRef<AbortController | null>(null);
  const [lastTest, setLastTest] = useState<ConnectionOutcome | null>(() => initialOutcome(task));

  const {values, check} = form;
  useLeaveGuard(form.leave, isUnsaved(form.autosave.status.kind));
  const key = connectionKey(values);
  const outcome = lastTest?.valuesKey === key ? lastTest : null;
  const recheck = recheckReason(lastTest, key, values.fhirServerBaseUrl);
  const complete = isCheckComplete(check);
  const issues = new Set([...Object.keys(check.errors), ...check.missing]).size;
  const status = form.autosave.status.kind;
  const settled = status === AUTOSAVE_STATUS.saved || status === AUTOSAVE_STATUS.pending || status === AUTOSAVE_STATUS.saving;
  const blockedReason = complete ? undefined : t('server.test.hintMissing', {count: issues});
  const changed = completedValues ? changedFields(values, completedValues) : [];
  const edited = changed.length > 0 || (completedValues !== null && Object.keys(lagDraft).length > 0);
  const errorCount = Object.keys(check.errors).length;
  const testPassed = outcome?.success === true;
  const ready = complete && testPassed;
  const {labelKey, ...chip} = headerStatus({taskStatus, edited, ready, errorCount});

  const undoChanges = () => {
    setLagDraft({});
    if (completedValues) {
      changed.forEach(name =>
        form.update(name, current => ({
          ...current,
          [name]: completedValues[name]
        }))
      );
    }
    notifySuccess(t('server.leaveToast.undone'));
  };

  const revertSaved = async (previous: Partial<ServerTaskValues>) => {
    try {
      await revertTask(previous);
      notifySuccess(t('server.leaveToast.undone'));
    } catch {
      notifyError(t('server.saveFailed'));
    }
  };

  const announceLeave = () => {
    const unsavable = status === AUTOSAVE_STATUS.conflict || status === AUTOSAVE_STATUS.blocked;
    if (!completedValues || changed.length === 0 || unsavable) {
      return;
    }
    const title = t('tasks.titles.Server');
    const message = ready
      ? t('server.leaveToast.saved', {task: title})
      : `${t('server.leaveToast.savedIncomplete', {task: title})} ${t('server.leaveToast.locked', {count: SERVER_DEPENDENTS.length})}`;
    const previous = Object.fromEntries(changed.map(name => [name, completedValues[name]]));
    notifySuccess(message, {label: t('server.leaveToast.undo'), onAction: () => void revertSaved(previous)});
  };

  // Raised on unmount, since leaving has several routes.
  const onClose = useRef(announceLeave);
  onClose.current = announceLeave;
  useEffect(() => {
    dismissActions();
    return () => onClose.current();
  }, [dismissActions]);

  const url = form.field(SERVER_FIELD.URL);
  const lag = form.field(SERVER_FIELD.LAG);
  const lagPartErrors = Object.fromEntries(LAG_PARTS.map(part => [part, form.error(lagPartPath(part))]));

  const changeLag = (duration: string | undefined, draft: LagDraft) => {
    setLagDraft(draft);
    lag.onCommit(duration);
  };

  const runTest = async () => {
    const run = new AbortController();
    testRun.current = run;
    setTesting(true);
    setCancelled(false);
    const tested = () => ({valuesKey: key, url: values.fhirServerBaseUrl, testedOn: new Date().toISOString()});
    try {
      const response = await form.autosave.runEvidenceAction(rowVersion => {
        run.signal.throwIfAborted();
        return client.testServerConnection(rowVersion, run.signal);
      });
      if (response) {
        setLastTest({...tested(), success: response.result.success, messageKey: response.result.messageKey});
        if (response.result.success) {
          notifySuccess(t('server.test.passedToast'));
        } else {
          notifyInfo(t('server.test.failedToast'));
        }
      }
    } catch {
      if (run.signal.aborted) {
        setCancelled(!testPassed);
        notifySuccess(t(testPassed ? 'server.test.retestCancelledToast' : 'server.test.cancelledToast'));
      } else {
        setLastTest({...tested(), success: false, requestFailed: true});
        notifyInfo(t('server.test.failedToast'));
      }
    } finally {
      setTesting(false);
    }
  };

  const goTo = async (id: RouteId) => {
    if (await form.leave()) {
      void navigate({to: {id}});
    }
  };

  // Breaking a completed task locks Step 2 again.
  const backToHome = !ready && (completedValues !== null || lastTest?.success === true);

  const goNext = () => {
    if (issues > 0) {
      form.showIssues();
    } else if (!testPassed) {
      const button = form.rootRef.current?.querySelector<HTMLElement>('.nhsn-link__server-test-action button');
      button?.focus({preventScroll: true});
      button?.scrollIntoView?.(SHOW_ISSUE_SCROLL);
      if (!testing) {
        notifyInfo(t('server.footer.runTestToast'));
      }
    } else {
      void goTo(ROUTE_ID.HSLOC);
    }
  };

  useTaskFooter(
    {
      previousLabel: t('server.previous'),
      nextLabel: t(backToHome ? 'tasks.page.backToHome' : 'server.next'),
      nextShortLabel: backToHome ? t('tasks.page.backToHome') : undefined,
      nextDisabled: false,
      remaining: issues,
      pendingLabel: testPassed ? null : t('server.footer.runTest'),
      edited,
      doneLabel: form.hasBlockingErrors ? null : t('server.footer.complete')
    },
    {
      onPrevious: () => void goTo(ROUTE_ID.FACILITY),
      onNext: goNext,
      onShowIssues: form.showIssues
    }
  );

  return (
    <div className="nhsn-link__server">
      <div className="nhsn-link__server-page">
        {header}
        <PageHeader
          title={t('server.title')}
          overline={t('tasks.page.overline', {
            step: SERVER_STEP,
            title: t(`dashboard.steps.${SERVER_STEP}.title`)
          })}
          status={{...chip, label: t(labelKey, {count: errorCount})}}
          description={t('server.lead')}
          worksheetActions={
            <>
              <Button
                label={t('tasks.page.downloadWorksheet')}
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.DOWNLOAD}
                iconRight={null}
                onClick={() => onDownloadWorksheet?.()}
              />
              <Button
                label={t('tasks.page.uploadWorksheet')}
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.UPLOAD}
                iconRight={null}
                onClick={() => onUploadWorksheet?.()}
              />
            </>
          }
          experts={<Chip tone={CHIP_TONE.EXPERT} icon={ICON_NAME.EXPERT_IT_EHR} label={t('server.supportIt')} />}
          finish={{
            label: t('tasks.finish.label'),
            content: (
              <>
                <p>
                  <strong>{t('tasks.finish.doneWhen')}</strong> {t('server.finish.done')}
                </p>
                <p>
                  <strong>{t('tasks.finish.whoCanHelp')}</strong> {t('server.finish.help')}
                </p>
                <p>
                  <Link variant={LINK_VARIANT.INLINE} label={t('tasks.finish.learnMore')} onClick={() => setExpertsOpen(true)} />
                </p>
              </>
            )
          }}
        />

        <main className="nhsn-link__server-main" ref={form.rootRef}>
          <p role="status" className="nhsn-link__visually-hidden">
            {t(AUTOSAVE_STATUS_LABEL_KEYS[status])}
          </p>
          {edited && (
            <EditingBanner
              remaining={issues}
              pendingAction={t('server.edit.runTest')}
              complete={ready}
              dependents={SERVER_DEPENDENTS}
              onUndo={undoChanges}
            />
          )}
          {form.showSummary && status === AUTOSAVE_STATUS.retrying && <Alert tone={ALERT_TONE.DANGER} title={t('server.saveFailed')} />}
          {(status === AUTOSAVE_STATUS.conflict || status === AUTOSAVE_STATUS.blocked) && (
            <Alert tone={ALERT_TONE.DANGER} title={t(AUTOSAVE_STATUS_LABEL_KEYS[status])} />
          )}

          <Section title={t('server.info.title')} description={t('server.info.body')}>
            <TextField
              label={t('server.url.label')}
              value={url.value ?? ''}
              onChange={value => url.onChange(value)}
              onBlur={url.onBlur}
              placeholder={t('server.url.placeholder')}
              hint={t('server.url.hint')}
              error={url.error}
              info={
                <Tooltip
                  label={t('server.moreAbout', {
                    field: t('server.url.label')
                  })}
                  text={t('server.url.info')}
                />
              }
            />
          </Section>

          <AcquisitionSection
            concurrent={form.field(SERVER_FIELD.MAX_CONCURRENT)}
            retries={form.field(SERVER_FIELD.MAX_RETRIES)}
            minPull={form.field(SERVER_FIELD.MIN_PULL)}
            maxPull={form.field(SERVER_FIELD.MAX_PULL)}
            lag={{
              duration: lag.value,
              draft: lagDraft,
              onChange: changeLag,
              onBlur: lag.onBlur,
              error: lag.error,
              partErrors: lagPartErrors
            }}
          />

          <ConnectionTestSection
            outcome={outcome}
            recheck={recheck}
            tested={lastTest !== null}
            testing={testing}
            cancelled={cancelled}
            canTest={complete && settled}
            blockedReason={blockedReason}
            onTest={() => void runTest()}
            onCancel={() => testRun.current?.abort()}
          />
        </main>
      </div>
      <ExpertsDialog
        open={expertsOpen}
        onClose={() => setExpertsOpen(false)}
        onMoreInHelp={() => {
          setExpertsOpen(false);
          onMoreInHelp?.();
        }}
      />
    </div>
  );
}
