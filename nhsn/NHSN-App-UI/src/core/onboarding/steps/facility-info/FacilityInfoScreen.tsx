import {useEffect, useId, useRef, useState} from 'react';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {FacilityTaskValues, OnboardingTaskState, ReportingPlan, UserInfoResponse} from '../../../api/contracts';
import {Accordion, Alert, Button, Chip, Dialog, Icon, Link, Select, Tooltip} from '../../../fields';
import {useHelp} from '../../../help';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {NAVIGATION_OUTCOME, ROUTE_ID} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {
  ICON_NAME,
  NEW_BUTTON_SIZE,
  NEW_BUTTON_VARIANT,
  ONBOARDING_TASKS_QUERY_KEY,
  QUERY_KEYS
} from '../../../shared/appConstants';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {hasFormatErrors, isCheckComplete} from '../../tasks/taskCheck';
import {TaskPage} from '../../tasks/TaskPage';
import {useTaskForm} from '../../tasks/useTaskForm';
import {FACILITY_FIELD} from './validate';
import {BlockedTaskList} from './BlockedTaskList';
import {ExpertsDialog} from './ExpertsDialog';
import {buildSamplePlan, FACILITY_STATUS, FACILITY_STATUS_CHIP, isSamplePlanEnabled} from './facilityInfo.constants';
import type {FacilityStatus} from './facilityInfo.constants';
import {SaveChangesDialog} from './SaveChangesDialog';
import {ReportingPlanTable} from './ReportingPlanTable';
import './FacilityInfoScreen.css';

const TASK = 'Facility';

type ExitDestination = typeof ROUTE_ID.DASHBOARD | typeof ROUTE_ID.SERVER;

/** Facility Details (Step 1, task 1): the facility's time zone and the DMRP acknowledgement. */
export function FacilityInfoScreen({user}: {user: UserInfoResponse}) {
  const api = useApiClient();
  const timezones = useQuery({
    queryKey: [QUERY_KEYS.TIMEZONES],
    queryFn: () => api.getTimezones(),
    staleTime: Infinity
  });
  const plan = useQuery({
    queryKey: [QUERY_KEYS.REPORTING_PLAN],
    queryFn: () => api.getReportingPlan()
  });

  return (
    <TaskPage task={TASK}>
      {({initialValues, rowVersion, reload}) => (
        <FacilityInfoForm
          user={user}
          initialValues={initialValues}
          rowVersion={rowVersion}
          timezones={timezones.data}
          timezonesFailed={timezones.isError}
          plan={plan}
          onReload={() => void reload()}
        />
      )}
    </TaskPage>
  );
}

interface FacilityInfoFormProps {
  user: UserInfoResponse;
  initialValues: FacilityTaskValues;
  rowVersion: string | null;
  timezones: ReadonlyArray<{id: string; displayName: string}> | undefined;
  timezonesFailed: boolean;
  plan: {
    data?: ReportingPlan;
    isPending: boolean;
    isError: boolean;
    refetch: () => unknown;
  };
  onReload: () => void;
}

function FacilityInfoForm({user, initialValues, rowVersion, timezones, timezonesFailed, plan, onReload}: FacilityInfoFormProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const queryClient = useQueryClient();
  const {navigate, navigating} = useRouter();
  const {notifySuccess} = useNotifications();
  const [helpOpen, setHelpOpen] = useState(false);
  const remainId = useId();
  const [expertsOpen, setExpertsOpen] = useState(false);
  const help = useHelp();
  // When the plan was approved on this page; the BFF keeps only the yes/no, so a reload has no time.
  const [approvedAt, setApprovedAt] = useState<Date | null>(null);

  const tasks = useQuery({
    queryKey: ONBOARDING_TASKS_QUERY_KEY,
    queryFn: () => api.getOnboardingTasks()
  });
  const savedStatus = tasks.data?.find(state => state.key === TASK)?.status;

  const form = useTaskForm({
    facilityId: user.facilityId ?? '',
    task: TASK,
    initialValues,
    rowVersion,
    onSaved: (saved: OnboardingTaskState[]) => queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, saved)
  });
  const {kind} = form.autosave.status;
  useLeaveGuard(form.leave, isUnsaved(kind));
  // The values the task had when it opened already complete; undefined until the task list has loaded.
  const [baseline, setBaseline] = useState<FacilityTaskValues | null | undefined>(undefined);
  const [leaveTarget, setLeaveTarget] = useState<ExitDestination | null>(null);
  const [discardedTarget, setDiscardedTarget] = useState<ExitDestination | null>(null);
  useEffect(() => {
    if (baseline === undefined && tasks.data) {
      setBaseline(savedStatus === 'Complete' ? initialValues : null);
    }
  }, [baseline, tasks.data, savedStatus, initialValues]);

  // Preselect the device's time zone once the list is in and nothing is chosen yet.
  const preselected = useRef(false);
  useEffect(() => {
    if (preselected.current || !timezones || form.values.timeZone) {
      return;
    }
    preselected.current = true;
    const detected = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (timezones.some(zone => zone.id === detected)) {
      form.update(FACILITY_FIELD.timeZone, values => ({
        ...values,
        timeZone: detected
      }));
    }
  }, [timezones, form.values.timeZone, form.update]);

  const timeZone = form.field(FACILITY_FIELD.timeZone);
  const acknowledged = form.values.reportingPlanAcknowledged === true;
  const editing = Boolean(baseline) && (form.values.timeZone ?? null) !== (baseline?.timeZone ?? null);
  // TEMPORARY, development builds only: a facility with no reporting plan sees a sample one, so onboarding can go on.
  const planIsSample = isSamplePlanEnabled() && !plan.isPending && !plan.isError && (plan.data?.rows.length ?? 0) === 0;
  const shownPlan = planIsSample ? buildSamplePlan(new Date()) : plan.data;
  const planShown = (shownPlan?.rows.length ?? 0) > 0;
  const stuck = kind === AUTOSAVE_STATUS.conflict || kind === AUTOSAVE_STATUS.blocked;
  // Leaving saves first, so Next only needs the form to be complete, not the BFF to have said so yet.
  const canContinue = isCheckComplete(form.check);
  const missingFields = form.check.missing;
  const errorCount = Object.keys(form.check.errors).length + (form.hasBlockingErrors && !hasFormatErrors(form.check) ? 1 : 0);
  const itemsLeft = missingFields.length + errorCount;
  const status: FacilityStatus = editing
    ? FACILITY_STATUS.EDITING
    : canContinue
      ? FACILITY_STATUS.COMPLETE
      : errorCount > 0
        ? FACILITY_STATUS.ERRORS
        : form.values.timeZone || acknowledged || savedStatus === 'InProgress'
          ? FACILITY_STATUS.PROGRESS
          : FACILITY_STATUS.READY;
  const remainingNote = itemsLeft === 1 && missingFields.length === 1 ? t(`facilityDetails.remaining.${missingFields[0]}`) : undefined;
  const showMe = () => {
    missingFields.forEach(path => form.touch(path));
    document.getElementById(timeZone.id)?.focus();
  };
  const setAcknowledged = (value: boolean) => {
    setApprovedAt(value ? new Date() : null);
    form.update(FACILITY_FIELD.reportingPlanAcknowledged, values => ({
      ...values,
      reportingPlanAcknowledged: value
    }));
  };

  const goTo = (id: ExitDestination) => void navigate({to: {id}});
  const requestLeave = (id: ExitDestination) => (editing ? setLeaveTarget(id) : goTo(id));

  const restoreBaseline = () => {
    if (!baseline) {
      return;
    }
    form.update(FACILITY_FIELD.timeZone, values => ({
      ...values,
      timeZone: baseline.timeZone
    }));
  };
  const undoEdits = () => {
    restoreBaseline();
    notifySuccess(t('facilityDetails.editing.undone'));
  };
  const discardAndLeave = () => {
    restoreBaseline();
    setDiscardedTarget(leaveTarget);
    setLeaveTarget(null);
    notifySuccess(t('facilityDetails.editing.discarded'));
  };
  const saveAndLeave = async () => {
    const target = leaveTarget;
    if (!target) {
      return;
    }
    const outcome = await navigate({to: {id: target}});
    setLeaveTarget(null);
    if (outcome === NAVIGATION_OUTCOME.COMMITTED) {
      setBaseline(canContinue ? form.values : null);
      notifySuccess(
        t(canContinue ? 'facilityDetails.editing.saved' : 'facilityDetails.editing.savedIncomplete', {task: t('dashboard.tasks.facility')})
      );
    }
  };
  // Leaves once the restored values are in the form, so the leave guard saves them and not the edit.
  useEffect(() => {
    if (discardedTarget && !editing) {
      setDiscardedTarget(null);
      goTo(discardedTarget);
    }
  }, [discardedTarget, editing]);

  return (
    <div className="nhsn-link__facility" ref={form.rootRef as React.RefObject<HTMLDivElement>}>
      <main className="nhsn-link__facility-main">
        <p className="nhsn-link__facility-step">
          {t('dashboard.stepLabel', {step: 1})} — {t('dashboard.steps.1.title')}
        </p>

        <header className="nhsn-link__facility-head">
          <div className="nhsn-link__facility-title">
            <h1>{t('steps.facilityInfo')}</h1>
            <Chip status={FACILITY_STATUS_CHIP[status].status} label={t(FACILITY_STATUS_CHIP[status].labelKey, {count: errorCount})} />
          </div>
          <p className="nhsn-link__facility-muted">{t('facilityDetails.subtitle')}</p>
        </header>

        <div className="nhsn-link__facility-meta">
          <span className="nhsn-link__facility-tag">{t('facilityDetails.supportYou')}</span>
          <Accordion
            items={[
              {
                title: t('facilityDetails.whatFinishes'),
                content: (
                  <>
                    <p>
                      <b>{t('facilityDetails.doneWhenLabel')}</b> {t('facilityDetails.doneWhen')}
                    </p>
                    <p>
                      <b>{t('facilityDetails.whoCanHelpLabel')}</b> {t('facilityDetails.whoCanHelp')}
                    </p>
                    <p>
                      <Link
                        label={`${t('facilityDetails.learnMorePrefix')} ${t('facilityDetails.learnMoreExperts')}`}
                        onClick={() => setExpertsOpen(true)}
                      />
                    </p>
                  </>
                )
              }
            ]}
          />
        </div>

        {stuck && (
          <Alert tone="warning" title={t(AUTOSAVE_STATUS_LABEL_KEYS[kind])}>
            {kind === AUTOSAVE_STATUS.conflict && (
              <Button label={t('tasks.autosave.reload')} variant={NEW_BUTTON_VARIANT.SECONDARY} iconRight={null} onClick={onReload} />
            )}
          </Alert>
        )}
        {form.showSummary && !stuck && (
          <div data-task-summary tabIndex={-1}>
            <Alert tone="danger" title={t(AUTOSAVE_STATUS_LABEL_KEYS.invalid)} />
          </div>
        )}

        {editing && (
          <div className="nhsn-link__facility-editbn">
            <Alert
              tone="warning"
              title={t('facilityDetails.editing.title')}
              body={
                <>
                  <span className="nhsn-link__facility-editbn-text">{t('facilityDetails.editing.body')}</span>
                  <b className="nhsn-link__facility-editbn-lead">
                    {canContinue
                      ? t('facilityDetails.editing.noImpact')
                      : `${t('facilityDetails.editing.incomplete', {count: itemsLeft})} ${t('facilityDetails.editing.locked')}`}
                  </b>
                  {!canContinue && <BlockedTaskList />}
                </>
              }
            >
              <Button
                label={t('facilityDetails.editing.undo')}
                variant={NEW_BUTTON_VARIANT.SECONDARY}
                size={NEW_BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.REFRESH}
                iconRight={null}
                onClick={undoEdits}
              />
            </Alert>
          </div>
        )}

        <section className="nhsn-link__facility-section">
          <header>
            <h2>{t('facilityDetails.facilityHeading')}</h2>
            <p className="nhsn-link__facility-muted">{t('facilityDetails.facilitySubtitle')}</p>
          </header>
          <div className="nhsn-link__facility-card">
            <span className="nhsn-link__facility-card-icon">
              <Icon name={ICON_NAME.BUILDING} size={18} />
            </span>
            <span className="nhsn-link__facility-card-text">
              <span className="nhsn-link__facility-muted">{t('facilityDetails.facilityName')}</span>
              <b>{user.facilityName}</b>
            </span>
          </div>
          <Select
            id={timeZone.id}
            label={t('facilityDetails.timeZoneLabel')}
            placeholder={t('facility.timeZone.placeholder')}
            options={(timezones ?? []).map(zone => ({
              value: zone.id,
              label: zone.displayName
            }))}
            value={timeZone.value ?? ''}
            onChange={timeZone.onCommit}
            onBlur={timeZone.onBlur}
            error={timeZone.error ?? (timezonesFailed ? t('facility.timeZone.loadFailed') : undefined)}
            hint={t('facilityDetails.timeZoneHint')}
            required
          />
        </section>

        <section className="nhsn-link__facility-section">
          <header>
            <h2>{t('facilityDetails.planHeading')}</h2>
            <p className="nhsn-link__facility-muted">
              {t('facilityDetails.planSubtitle')}{' '}
              <Tooltip label={t('facilityDetails.planTipLabel')} text={t('facilityDetails.planTip')} />
            </p>
          </header>

          {plan.isError && (
            <Alert tone="warning" title={t('facility.dmrp.unavailableTitle')}>
              <Button
                label={t('facility.dmrp.retry')}
                variant={NEW_BUTTON_VARIANT.SECONDARY}
                iconRight={null}
                onClick={() => void plan.refetch()}
              />
            </Alert>
          )}
          {planIsSample && (
            <Alert tone="info" title={t('facility.dmrp.previewTitle')} body={t('facility.dmrp.previewBody')} />
          )}
          {!planIsSample && !plan.isPending && !plan.isError && !planShown && (
            <Alert tone="info" title={t('facility.dmrp.unavailableTitle')} body={t('facility.dmrp.unavailableBody')} />
          )}
          {shownPlan && planShown && <ReportingPlanTable plan={shownPlan} />}

          {acknowledged ? (
            <div className="nhsn-link__facility-approved" role="status">
              <span className="nhsn-link__facility-approved-icon">
                <Icon name={ICON_NAME.CHECK} size={18} />
              </span>
              <span className="nhsn-link__facility-approved-text">
                <strong>{t('facilityDetails.approved')}</strong>
                <span className="nhsn-link__facility-muted">
                  {approvedAt && `${t('facilityDetails.approvedAt', {when: formatApprovedAt(approvedAt)})} `}
                  {t('facilityDetails.approvedNote')}
                </span>
              </span>
              <Button
                label={t('facilityDetails.withdraw')}
                variant={NEW_BUTTON_VARIANT.SECONDARY}
                size={NEW_BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.REFRESH}
                iconRight={null}
                onClick={() => setAcknowledged(false)}
              />
            </div>
          ) : (
            <div className="nhsn-link__facility-actions">
              <Button
                label={t('facilityDetails.approve')}
                variant={NEW_BUTTON_VARIANT.SECONDARY}
                iconLeft={ICON_NAME.CHECK}
                iconRight={null}
                disabled={!planShown}
                onClick={() => setAcknowledged(true)}
              />
              <Button
                label={t('facility.dmrp.inaccurateQuestion')}
                variant={NEW_BUTTON_VARIANT.TERTIARY}
                size={NEW_BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.HELP}
                iconRight={null}
                onClick={() => setHelpOpen(true)}
              />
            </div>
          )}
        </section>

        <div className="nhsn-link__facility-footer" aria-busy={kind === AUTOSAVE_STATUS.saving || undefined}>
          <Button
            label={t('facility.previous')}
            variant={NEW_BUTTON_VARIANT.SECONDARY}
            iconLeft={ICON_NAME.ARROW_LEFT}
            iconRight={null}
            disabled={navigating}
            onClick={() => requestLeave(ROUTE_ID.DASHBOARD)}
          />
          <span className="nhsn-link__facility-grow" />
          {canContinue ? (
            <span className="nhsn-link__facility-done">
              <Icon name={ICON_NAME.CHECK} size={14} />
              {t('facility.saved.complete')}
            </span>
          ) : (
            <span className="nhsn-link__facility-remain" id={remainId}>
              <Icon name={ICON_NAME.INFO} size={14} />
              <span>
                {t('facilityDetails.remaining.count', {count: itemsLeft})}
                {remainingNote && <span className="nhsn-link__facility-remain-what">: {remainingNote}</span>}
              </span>
              <Button
                label={t('facilityDetails.remaining.showMe')}
                variant={NEW_BUTTON_VARIANT.TERTIARY}
                size={NEW_BUTTON_SIZE.SM}
                iconRight={null}
                onClick={showMe}
              />
            </span>
          )}
          <Button label={t('facility.next')} disabled={!canContinue || navigating} onClick={() => requestLeave(ROUTE_ID.SERVER)} />
        </div>
      </main>

      <SaveChangesDialog
        open={leaveTarget !== null}
        complete={canContinue}
        busy={navigating}
        onKeepEditing={() => setLeaveTarget(null)}
        onDiscard={discardAndLeave}
        onSave={() => void saveAndLeave()}
      />
      <ExpertsDialog
        open={expertsOpen}
        onClose={() => setExpertsOpen(false)}
        onOpenHelp={() => help.open({view: 'faqs', step: 1})}
      />

      <Dialog
        open={helpOpen}
        title={t('facilityDetails.helpTitle')}
        closeLabel={t('common:actions.close')}
        onClose={() => setHelpOpen(false)}
      >
        <p>{t('facilityDetails.helpBody1')}</p>
        <p>{t('facilityDetails.helpBody2')}</p>
      </Dialog>
    </div>
  );
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'] as const;

/** "18 Dec, 14:05", as the design prints a time. */
function formatApprovedAt(date: Date): string {
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${date.getDate()} ${MONTHS[date.getMonth()]}, ${pad(date.getHours())}:${pad(date.getMinutes())}`;
}
