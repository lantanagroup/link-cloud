import {useEffect, useState, useRef} from 'react';
import {useTranslation} from 'react-i18next';
import type {EncounterTaskValues, OnboardingTaskState} from '../../../api/contracts';
import {Alert, Button, Chip, Dialog, Link, PageHeader} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {ROUTE_ID, type RouteId} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {
  ALERT_TONE,
  BUTTON_SIZE,
  BUTTON_VARIANT,
  CHIP_TONE,
  ENCOUNTER_TASK,
  ICON_NAME,
  LINK_VARIANT,
  WORKSHEET_DOWNLOAD,
  TASK_COMPLETE,
  TASK_KEY
} from '../../../shared/appConstants';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {EditingBanner} from '../../tasks/EditingBanner';
import {useFocusAfterUndo} from '../../tasks/useFocusAfterUndo';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {TaskWorksheetActions} from '../../tasks/TaskWorksheetActions';
import {isCheckComplete} from '../../tasks/taskCheck';
import {useTaskFooter} from '../../TaskFooterHost';
import {useTaskForm} from '../../tasks/useTaskForm';
import {headerStatus} from '../../tasks/headerStatus';
import {taskOverline} from '../../taskSteps';
import {useNextTask} from '../../useNextTask';
import {
  ADD_SYSTEM_NOTE_ID,
  ENCOUNTER_DEPENDENTS,
  ENCOUNTER_FIELD,
  encounterErrorMessage
} from './encounter.constants';
import {EncounterCodeDialog} from './EncounterCodeDialog';
import {EncounterGroupSection} from './EncounterGroupSection';
import {addSystem, groupsOf, hasBlankSystem, isBlankRow, mappingsFingerprint, removeRow, removeSystem} from './mappings';
import type {EncounterStepProps} from './types';
import './EncounterStep.css';

export function EncounterStep({facilityId, header, task, onSaved, onMoreInHelp}: EncounterStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const {notifySuccess, dismissActions} = useNotifications();
  const [expertsOpen, setExpertsOpen] = useState(false);
  const [referenceOpen, setReferenceOpen] = useState(false);
  const [issueRow, setIssueRow] = useState<{index: number} | null>(null);
  const lastShownRow = useRef(-1);
  const [removing, setRemoving] = useState<number | null>(null);
  const [focusSystem, setFocusSystem] = useState<{position: number} | null>(null);
  const [taskStatus, setTaskStatus] = useState(task.status);
  const [completedValues, setCompletedValues] = useState<EncounterTaskValues | null>(() =>
    task.status === TASK_COMPLETE ? task.values : null
  );

  const handleSaved = (tasks: OnboardingTaskState[]) => {
    const saved = tasks.find(state => state.key === ENCOUNTER_TASK);
    if (saved) {
      setTaskStatus(saved.status);
      if (saved.status === TASK_COMPLETE) {
        setCompletedValues(current => current ?? form.autosave.savedValues());
      }
    }
    onSaved(tasks);
  };

  const errorMessage = (path: string, code: string) => {
    const message = encounterErrorMessage(path, code, form.values.mappings);
    return message && t(message.key, message.values);
  };

  const form = useTaskForm({
    facilityId,
    task: ENCOUNTER_TASK,
    initialValues: task.values,
    rowVersion: task.rowVersion,
    onSaved: handleSaved,
    errorMessage
  });

  const {values, check} = form;
  const groups = groupsOf(values);
  const complete = isCheckComplete(check);
  const issues = new Set([...Object.keys(check.errors), ...check.missing]).size;
  const errorCount = Object.keys(check.errors).length;
  const status = form.autosave.status.kind;
  const edited = completedValues !== null && mappingsFingerprint(values) !== mappingsFingerprint(completedValues);
  const {labelKey, ...chip} = headerStatus({
    taskStatus,
    edited,
    ready: complete,
    errorCount
  });
  const addBlocked = hasBlankSystem(values);
  const mappingsError = form.error(ENCOUNTER_FIELD.MAPPINGS);

  useEffect(() => {
    dismissActions();
  }, [dismissActions]);

  const focusAfterUndo = useFocusAfterUndo(form.rootRef);

  const undoChanges = () => {
    if (completedValues) {
      focusAfterUndo();
      form.update(ENCOUNTER_FIELD.MAPPINGS, () => completedValues);
      notifySuccess(t('mapEncounterCodes.undone'));
    }
  };

  const withUndo = (message: string, change: (current: EncounterTaskValues) => EncounterTaskValues) => {
    const before = form.values;
    form.update(ENCOUNTER_FIELD.MAPPINGS, change);
    notifySuccess(message, {
      label: t('mapEncounterCodes.undo'),
      onAction: () => form.update(ENCOUNTER_FIELD.MAPPINGS, () => before)
    });
  };

  const removeSystemAt = (position: number) => {
    withUndo(t('mapEncounterCodes.systemRemoved'), current => removeSystem(current, position));
    setRemoving(null);
    setFocusSystem({position});
  };

  const askToRemoveSystem = (position: number) =>
    groups[position].rows.some(({row}) => !isBlankRow(row)) ? setRemoving(position) : removeSystemAt(position);

  useEffect(() => {
    if (focusSystem) {
      const fields = form.rootRef.current?.querySelectorAll<HTMLInputElement>('[data-code-system] input') ?? [];
      fields[Math.min(focusSystem.position, fields.length - 1)]?.focus();
    }
  }, [focusSystem]);

  /** The row with a problem may be on another page of its table; each table opens the page that holds it. */
  const revealRow = (problems: typeof check, after = -1) => {
    const rowPrefix = `${ENCOUNTER_FIELD.MAPPINGS}[`;
    const rows = [...Object.keys(problems.errors), ...problems.missing]
      .filter(path => path.startsWith(rowPrefix))
      .map(path => Number.parseInt(path.slice(rowPrefix.length), 10))
      .sort((a, b) => a - b);
    if (rows.length > 0) {
      const index = rows.find(row => row > after) ?? rows[0];
      lastShownRow.current = index;
      setIssueRow({index});
    }
  };

  // Each "Show me" moves on to the next problem row, then starts over.
  const showNextIssue = () => {
    form.showIssues();
    revealRow(check, lastShownRow.current);
  };

  // A bad value holds the user here; a value still missing does not.
  const leave = async () => {
    const left = await form.leave();
    if (!left) {
      revealRow({errors: check.errors, missing: []});
    }
    return left;
  };
  useLeaveGuard(leave, isUnsaved(form.autosave.status.kind));

  const goTo = async (id: RouteId) => {
    if (await leave()) {
      void navigate({to: {id}});
    }
  };

  const {nextRoute, ...nextLabels} = useNextTask(TASK_KEY.ENCOUNTER);

  const goNext = () => {
    if (issues > 0) {
      form.showIssues();
      revealRow(check);
    } else {
      void goTo(nextRoute);
    }
  };

  useTaskFooter(
    {
      previousLabel: t('mapEncounterCodes.previous'),
      ...nextLabels,
      nextDisabled: false,
      remaining: issues,
      pendingLabel: null,
      edited,
      doneLabel: form.hasBlockingErrors || !complete ? null : t('mapEncounterCodes.footer.complete')
    },
    {
      onPrevious: () => void goTo(ROUTE_ID.HSLOC),
      onNext: goNext,
      onShowIssues: showNextIssue
    }
  );

  return (
    <>
      <main className="nhsn-link__task-page" ref={form.rootRef}>
        {header}
        <PageHeader
          title={t('mapEncounterCodes.title')}
          overline={taskOverline(t, TASK_KEY.ENCOUNTER)}
          status={{...chip, label: t(labelKey, {count: errorCount})}}
          description={t('mapEncounterCodes.lead')}
          worksheetActions={<TaskWorksheetActions worksheet={WORKSHEET_DOWNLOAD.ENCOUNTER} />}
          experts={<Chip tone={CHIP_TONE.EXPERT} icon={ICON_NAME.EXPERT_MAPPING} label={t('tasks.experts.mapping.name')} />}
          finish={{
            label: t('tasks.finish.label'),
            content: (
              <>
                <p>
                  <strong>{t('tasks.finish.doneWhen')}</strong> {t('mapEncounterCodes.finish.done')}
                </p>
                <p>
                  <strong>{t('tasks.finish.whoCanHelp')}</strong> {t('mapEncounterCodes.finish.help')}
                </p>
                <p>
                  <Link variant={LINK_VARIANT.INLINE} label={t('tasks.finish.learnMore')} onClick={() => setExpertsOpen(true)} />
                </p>
              </>
            )
          }}
        />

        <p role="status" className="nhsn-link__visually-hidden">
          {t(AUTOSAVE_STATUS_LABEL_KEYS[status])}
        </p>
        {edited && <EditingBanner remaining={issues} complete={complete} dependents={ENCOUNTER_DEPENDENTS} onUndo={undoChanges} />}
        {form.showSummary && status === AUTOSAVE_STATUS.retrying && (
          <Alert tone={ALERT_TONE.DANGER} title={t('mapEncounterCodes.saveFailed')} />
        )}
        {(status === AUTOSAVE_STATUS.conflict || status === AUTOSAVE_STATUS.blocked) && (
          <Alert tone={ALERT_TONE.DANGER} title={t(AUTOSAVE_STATUS_LABEL_KEYS[status])} />
        )}

        {groups.map((group, position) => (
          <EncounterGroupSection
            key={group.id}
            form={form}
            group={group}
            position={position}
            issueRow={issueRow}
            onBrowse={() => setReferenceOpen(true)}
            onRemoveSystem={askToRemoveSystem}
            onRemoveRow={index => withUndo(t('mapEncounterCodes.mappingRemoved'), current => removeRow(current, index))}
          />
        ))}
        {mappingsError && (
          <p className="nhsn-link__encounter-error" role="alert">
            {mappingsError}
          </p>
        )}

        <div className="nhsn-link__encounter-add-system">
          <Button
            variant={BUTTON_VARIANT.SECONDARY}
            size={BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.PLUS}
            iconRight={null}
            label={t('mapEncounterCodes.addSystem')}
            disabled={addBlocked}
            ariaDescribedBy={ADD_SYSTEM_NOTE_ID}
            onClick={() => form.update(ENCOUNTER_FIELD.SYSTEMS, addSystem)}
          />
          <p id={ADD_SYSTEM_NOTE_ID} className="nhsn-link__encounter-hint">
            {t('mapEncounterCodes.addSystemNote')}
          </p>
        </div>
      </main>
      <Dialog
        open={removing !== null}
        title={t('mapEncounterCodes.confirmRemove.title')}
        closeLabel={t('common:actions.close')}
        onClose={() => setRemoving(null)}
        footer={
          <>
            <Button
              label={t('mapEncounterCodes.confirmRemove.cancel')}
              variant={BUTTON_VARIANT.TERTIARY}
              iconRight={null}
              onClick={() => setRemoving(null)}
            />
            <Button
              label={t('mapEncounterCodes.confirmRemove.confirm')}
              iconLeft={ICON_NAME.TRASH}
              iconRight={null}
              onClick={() => removing !== null && removeSystemAt(removing)}
            />
          </>
        }>
        <p>{t('mapEncounterCodes.confirmRemove.body')}</p>
      </Dialog>
      <EncounterCodeDialog
        open={referenceOpen}
        onClose={() => setReferenceOpen(false)}
        usedTargets={values.mappings?.map(row => row.encounterType ?? '') ?? []}
      />
      <ExpertsDialog
        open={expertsOpen}
        onClose={() => setExpertsOpen(false)}
        onMoreInHelp={() => {
          setExpertsOpen(false);
          onMoreInHelp?.();
        }}
      />
    </>
  );
}
