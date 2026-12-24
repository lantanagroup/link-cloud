import {useEffect, useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {EncounterTaskValues, OnboardingTaskState} from '../../../api/contracts';
import {Alert, Button, Chip, Link, PageHeader} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {ROUTE_ID, type RouteId} from '../../../routing/constants';
import {routeForTask} from '../../../routing/routes';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {
  ALERT_TONE,
  BUTTON_SIZE,
  BUTTON_VARIANT,
  CHIP_TONE,
  ENCOUNTER_TASK,
  ICON_NAME,
  LINK_VARIANT,
  TASK_COMPLETE,
  TASK_KEY
} from '../../../shared/appConstants';
import {saveBlob} from '../../../shared/saveBlob';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {EditingBanner} from '../../tasks/EditingBanner';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {isCheckComplete} from '../../tasks/taskCheck';
import {useTaskFooter} from '../../TaskFooterHost';
import {useTaskForm} from '../../tasks/useTaskForm';
import {headerStatus} from '../server/constants';
import {
  ADD_SYSTEM_NOTE_ID,
  ENCOUNTER_DEPENDENTS,
  ENCOUNTER_FIELD,
  ENCOUNTER_STEP,
  ENCOUNTER_WORKSHEET_FILE,
  encounterErrorMessage
} from './encounter.constants';
import {EncounterCodeDialog} from './EncounterCodeDialog';
import {EncounterGroupSection} from './EncounterGroupSection';
import {addSystem, groupsOf, hasBlankSystem, mappingsFingerprint, removeRow, removeSystem} from './mappings';
import type {EncounterStepProps} from './types';
import './EncounterStep.css';

export function EncounterStep({facilityId, header, task, onSaved, onMoreInHelp}: EncounterStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const client = useApiClient();
  const {notifySuccess, notifyError, dismissActions} = useNotifications();
  const [expertsOpen, setExpertsOpen] = useState(false);
  const [referenceOpen, setReferenceOpen] = useState(false);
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
  useLeaveGuard(form.leave, isUnsaved(form.autosave.status.kind));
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

  const undoChanges = () => {
    if (completedValues) {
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

  const downloading = useRef(false);
  const downloadWorksheet = async () => {
    if (downloading.current) {
      return;
    }
    downloading.current = true;
    try {
      saveBlob(await client.getEncounterWorksheet(), ENCOUNTER_WORKSHEET_FILE);
    } catch {
      notifyError(t('mapEncounterCodes.worksheet.downloadFailed'));
    } finally {
      downloading.current = false;
    }
  };

  const goTo = async (id: RouteId) => {
    if (await form.leave()) {
      void navigate({to: {id}});
    }
  };

  const goNext = () => {
    if (issues > 0) {
      form.showIssues();
    } else {
      void goTo(routeForTask(TASK_KEY.POI) ?? ROUTE_ID.DASHBOARD);
    }
  };

  useTaskFooter(
    {
      previousLabel: t('mapEncounterCodes.previous'),
      nextLabel: t('tasks.page.nextTask', {task: t('tasks.titles.Poi')}),
      nextDisabled: false,
      remaining: issues,
      pendingLabel: null,
      edited,
      doneLabel: form.hasBlockingErrors || !complete ? null : t('mapEncounterCodes.footer.complete')
    },
    {
      onPrevious: () => void goTo(ROUTE_ID.HSLOC),
      onNext: goNext,
      onShowIssues: form.showIssues
    }
  );

  return (
    <div className="nhsn-link__encounter">
      <div className="nhsn-link__encounter-page">
        {header}
        <PageHeader
          title={t('mapEncounterCodes.title')}
          overline={t('tasks.page.overline', {
            step: ENCOUNTER_STEP,
            title: t(`dashboard.steps.${ENCOUNTER_STEP}.title`)
          })}
          status={{...chip, label: t(labelKey, {count: errorCount})}}
          description={t('mapEncounterCodes.lead')}
          worksheetActions={
            <>
              <Button
                label={t('tasks.page.downloadWorksheet')}
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.DOWNLOAD}
                iconRight={null}
                onClick={() => void downloadWorksheet()}
              />
              <Button
                label={t('tasks.page.uploadWorksheet')}
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.UPLOAD}
                iconRight={null}
                onClick={() => undefined}
              />
            </>
          }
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

        <main className="nhsn-link__encounter-main" ref={form.rootRef}>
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
              key={position}
              form={form}
              group={group}
              position={position}
              onBrowse={() => setReferenceOpen(true)}
              onRemoveSystem={at => withUndo(t('mapEncounterCodes.systemRemoved'), current => removeSystem(current, at))}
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
      </div>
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
    </div>
  );
}
