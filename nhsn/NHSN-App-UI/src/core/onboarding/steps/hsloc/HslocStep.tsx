import {useEffect, useMemo, useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {HslocTaskValues, OnboardingTaskState} from '../../../api/contracts';
import {Alert, Chip, Link, PageHeader} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {ROUTE_ID, type RouteId} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {ALERT_TONE, CHIP_TONE, HSLOC_TASK, ICON_NAME, LINK_VARIANT, TASK_COMPLETE, TASK_KEY, WORKSHEET_DOWNLOAD} from '../../../shared/appConstants';
import {useTaskFooter} from '../../TaskFooterHost';
import {taskOverline} from '../../taskSteps';
import {useNextTask} from '../../useNextTask';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {EditingBanner} from '../../tasks/EditingBanner';
import {useFocusAfterUndo} from '../../tasks/useFocusAfterUndo';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {headerStatus} from '../../tasks/headerStatus';
import {isCheckComplete} from '../../tasks/taskCheck';
import {TaskWorksheetActions} from '../../tasks/TaskWorksheetActions';
import {firstIssueRow, useMappingTable} from '../../tasks/useMappingTable';
import {useTaskForm} from '../../tasks/useTaskForm';
import {HSLOC_DEPENDENTS, HSLOC_MAPPINGS} from './constants';
import {hslocErrorKey} from './errorMessage';
import {HslocMappingsSection} from './HslocMappingsSection';
import {HslocReferenceDialog} from './HslocReferenceDialog';
import {mappedFrom, mappingsFingerprint} from './mappings';
import type {HslocStepProps} from './types';
import {useHslocRows} from './useHslocRows';
import './HslocStep.css';

export function HslocStep({facilityId, header, task, onSaved, onMoreInHelp, onUploadWorksheet}: HslocStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const {notifySuccess, dismissActions} = useNotifications();
  const [referenceOpen, setReferenceOpen] = useState(false);
  const [expertsOpen, setExpertsOpen] = useState(false);
  const tableRef = useRef<HTMLDivElement>(null);
  const [taskStatus, setTaskStatus] = useState(task.status);
  const [completedValues, setCompletedValues] = useState<HslocTaskValues | null>(() =>
    task.status === TASK_COMPLETE ? task.values : null
  );

  const handleSaved = (tasks: OnboardingTaskState[]) => {
    const saved = tasks.find(state => state.key === HSLOC_TASK);
    if (saved) {
      setTaskStatus(saved.status);
      if (saved.status === TASK_COMPLETE) {
        setCompletedValues(current => current ?? form.autosave.savedValues());
      }
    }
    onSaved(tasks);
  };

  const form = useTaskForm({
    facilityId,
    task: HSLOC_TASK,
    initialValues: task.values,
    rowVersion: task.rowVersion,
    onSaved: handleSaved,
    errorMessage: (path, code) => {
      const key = hslocErrorKey(path, code);
      return key && t(key);
    }
  });
  const {values, check} = form;
  const status = form.autosave.status.kind;
  useLeaveGuard(form.leave, isUnsaved(status));

  const table = useMappingTable({rows: values.mappings ?? [], tableRef});
  const actionsRef = useRef<HTMLDivElement>(null);
  const rows = useHslocRows(form, table.revealRow, (index, remaining) => {
    if (index < remaining) {
      table.revealRow(index);
    } else {
      actionsRef.current?.querySelector('button')?.focus();
    }
  });
  const referenceMappedFrom = useMemo(() => mappedFrom(rows.mappings), [rows.mappings]);
  const complete = isCheckComplete(check);
  const issues = new Set([...Object.keys(check.errors), ...check.missing]).size;
  const errorCount = Object.keys(check.errors).length;
  const edited = completedValues !== null && mappingsFingerprint(values) !== mappingsFingerprint(completedValues);
  const {labelKey, ...chip} = headerStatus({taskStatus, edited, ready: complete, errorCount});

  useEffect(() => {
    dismissActions();
  }, [dismissActions]);

  const focusAfterUndo = useFocusAfterUndo(form.rootRef);

  const undoChanges = () => {
    focusAfterUndo();
    if (completedValues) {
      rows.replaceAll(completedValues.mappings ?? []);
      notifySuccess(t('hslocStep.undone'));
    }
  };

  const goTo = async (id: RouteId) => {
    if (await form.leave()) {
      void navigate({to: {id}});
    }
  };

  const showIssues = () => {
    rows.revealAll();
    form.showIssues();
  };

  const {nextRoute, ...nextLabels} = useNextTask(TASK_KEY.HSLOC);

  const goNext = () => {
    const issueRow = firstIssueRow(HSLOC_MAPPINGS, check);
    if (issueRow === undefined) {
      void goTo(nextRoute);
      return;
    }
    showIssues();
    if (rows.mappings.length > 0) {
      table.revealRow(issueRow);
    }
  };

  useTaskFooter(
    {
      previousLabel: t('mapLocationCodes.previous'),
      ...nextLabels,
      nextDisabled: false,
      remaining: issues,
      pendingLabel: null,
      edited,
      doneLabel: form.hasBlockingErrors || !complete ? null : t('hslocStep.footer.complete')
    },
    {
      onPrevious: () => void goTo(ROUTE_ID.SERVER),
      onNext: goNext,
      onShowIssues: showIssues
    }
  );

  return (
    <>
      <main className="nhsn-link__task-page nhsn-link__hsloc" ref={form.rootRef}>
        {header}
        <PageHeader
          title={t('dashboard.tasks.hsloc')}
          overline={taskOverline(t, TASK_KEY.HSLOC)}
          description={t('mapLocationCodes.lead')}
          status={{...chip, label: t(labelKey, {count: errorCount})}}
          worksheetActions={<TaskWorksheetActions worksheet={WORKSHEET_DOWNLOAD.HSLOC} onUpload={onUploadWorksheet} />}
          experts={<Chip tone={CHIP_TONE.EXPERT} icon={ICON_NAME.EXPERT_MAPPING} label={t('help.expertsView.mapping.name')} />}
          finish={{
            label: t('tasks.finish.label'),
            content: (
              <>
                <p>
                  <strong>{t('tasks.finish.doneWhen')}</strong> {t('help.tasks.hsloc.done')}
                </p>
                <p>
                  <strong>{t('tasks.finish.whoCanHelp')}</strong> {t('help.tasks.hsloc.who')}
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
        {edited && <EditingBanner remaining={issues} complete={complete} dependents={HSLOC_DEPENDENTS} onUndo={undoChanges} />}
        {form.showSummary && status === AUTOSAVE_STATUS.retrying && <Alert tone={ALERT_TONE.DANGER} title={t('hslocStep.saveFailed')} />}
        {(status === AUTOSAVE_STATUS.conflict || status === AUTOSAVE_STATUS.blocked) && (
          <Alert tone={ALERT_TONE.DANGER} title={t(AUTOSAVE_STATUS_LABEL_KEYS[status])} />
        )}

        <HslocMappingsSection
          rows={rows}
          tableRef={tableRef}
          actionsRef={actionsRef}
          table={table}
          mappingsError={form.error(HSLOC_MAPPINGS)}
          onOpenReference={() => setReferenceOpen(true)}
        />
      </main>

      <HslocReferenceDialog open={referenceOpen} mappedFrom={referenceMappedFrom} onClose={() => setReferenceOpen(false)} />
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
