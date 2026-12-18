import {useEffect, useId, useRef, useState} from 'react';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {FacilityTaskValues, OnboardingTaskState, ReportingPlan, UserInfoResponse} from '../../../api/contracts';
import {LuArrowLeft, LuArrowRight, LuBuilding2, LuCheck, LuCircleHelp, LuInfo, LuRefreshCw} from 'react-icons/lu';
import {Alert, Button, Dialog, Link, Select, StepActions} from '../../../fields';
import {ROUTE_ID} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {
  BUTTON_VARIANT,
  ONBOARDING_TASKS_QUERY_KEY,
  QUERY_KEYS
} from '../../../shared/appConstants';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {isCheckComplete} from '../../tasks/taskCheck';
import {TaskPage} from '../../tasks/TaskPage';
import {useTaskForm} from '../../tasks/useTaskForm';
import {FACILITY_FIELD} from './validate';
import {ReportingPlanTable} from './ReportingPlanTable';

const TASK = 'Facility';

/** Facility Details (Step 1, task 1): the facility's time zone and the DMRP acknowledgement. */
export function FacilityInfoScreen({user}: {user: UserInfoResponse}) {
  const api = useApiClient();
  const timezones = useQuery({queryKey: [QUERY_KEYS.TIMEZONES], queryFn: () => api.getTimezones(), staleTime: Infinity});
  const plan = useQuery({queryKey: [QUERY_KEYS.REPORTING_PLAN], queryFn: () => api.getReportingPlan()});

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
  plan: {data?: ReportingPlan; isPending: boolean; isError: boolean; refetch: () => unknown};
  onReload: () => void;
}

function FacilityInfoForm({user, initialValues, rowVersion, timezones, timezonesFailed, plan, onReload}: FacilityInfoFormProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const queryClient = useQueryClient();
  const {navigate} = useRouter();
  const detailsId = useId();
  const [detailsOpen, setDetailsOpen] = useState(false);
  const [helpOpen, setHelpOpen] = useState(false);
  // When the plan was approved on this page; the BFF keeps only the yes/no, so a reload has no time.
  const [approvedAt, setApprovedAt] = useState<Date | null>(null);

  const tasks = useQuery({queryKey: ONBOARDING_TASKS_QUERY_KEY, queryFn: () => api.getOnboardingTasks()});
  const complete = tasks.data?.find(state => state.key === TASK)?.status === 'Complete';

  const form = useTaskForm({
    facilityId: user.facilityId ?? '',
    task: TASK,
    initialValues,
    rowVersion,
    onSaved: (saved: OnboardingTaskState[]) => queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, saved)
  });
  const {kind} = form.autosave.status;
  useLeaveGuard(form.leave, isUnsaved(kind));

  // Preselect the device's time zone once the list is in and nothing is chosen yet.
  const preselected = useRef(false);
  useEffect(() => {
    if (preselected.current || !timezones || form.values.timeZone) {
      return;
    }
    preselected.current = true;
    const detected = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (timezones.some(zone => zone.id === detected)) {
      form.update(FACILITY_FIELD.timeZone, values => ({...values, timeZone: detected}));
    }
  }, [timezones, form.values.timeZone, form.update]);

  const timeZone = form.field(FACILITY_FIELD.timeZone);
  const acknowledged = form.values.reportingPlanAcknowledged === true;
  const planRows = plan.data?.rows ?? [];
  const planShown = planRows.length > 0;
  const stuck = kind === AUTOSAVE_STATUS.conflict || kind === AUTOSAVE_STATUS.blocked;
  // Leaving saves first, so Next only needs the form to be complete, not the BFF to have said so yet.
  const canContinue = isCheckComplete(form.check) && acknowledged;
  const setAcknowledged = (value: boolean) => {
    setApprovedAt(value ? new Date() : null);
    form.update(FACILITY_FIELD.reportingPlanAcknowledged, values => ({...values, reportingPlanAcknowledged: value}));
  };

  const goTo = (id: typeof ROUTE_ID.DASHBOARD | typeof ROUTE_ID.SERVER) => void navigate({to: {id}});

  return (
    <div className="nhsn-link__facility" ref={form.rootRef as React.RefObject<HTMLDivElement>}>
      <main className="nhsn-link__facility-main">
        <p className="nhsn-link__facility-step">
          {t('dashboard.stepLabel', {step: 1})} — {t('dashboard.steps.1.title')}
        </p>

        <header className="nhsn-link__facility-head">
          <div className="nhsn-link__facility-title">
            <h1>{t('steps.facilityInfo')}</h1>
            {complete && <span className="nhsn-link__facility-chip">{t('facilityDetails.complete')}</span>}
          </div>
          <p className="nhsn-link__facility-muted">{t('facilityDetails.subtitle')}</p>
        </header>

        <div className="nhsn-link__facility-meta">
          <span className="nhsn-link__facility-tag">{t('facilityDetails.supportYou')}</span>
          <button
            type="button"
            className="nhsn-link__facility-disclosure"
            aria-expanded={detailsOpen}
            aria-controls={detailsId}
            onClick={() => setDetailsOpen(open => !open)}>
            {t('facilityDetails.whatFinishes')}
          </button>
          {detailsOpen && (
            <div id={detailsId} className="nhsn-link__facility-meta-body">
              <p>
                <b>{t('facilityDetails.doneWhenLabel')}</b> {t('facilityDetails.doneWhen')}
              </p>
              <p>
                <b>{t('facilityDetails.whoCanHelpLabel')}</b> {t('facilityDetails.whoCanHelp')}
              </p>
              <p>
                <Link variant="inline" prefix={t('facilityDetails.learnMorePrefix')} label={t('facilityDetails.learnMoreExperts')} />
              </p>
            </div>
          )}
        </div>

        {stuck && (
          <Alert tone="warning" title={t(AUTOSAVE_STATUS_LABEL_KEYS[kind])}>
            {kind === AUTOSAVE_STATUS.conflict && (
              <Button label={t('tasks.autosave.reload')} variant={BUTTON_VARIANT.OUTLINE} iconRight={null} onClick={onReload} />
            )}
          </Alert>
        )}
        {form.showSummary && !stuck && (
          <div data-task-summary tabIndex={-1}>
            <Alert tone="danger" title={t(AUTOSAVE_STATUS_LABEL_KEYS.invalid)} />
          </div>
        )}

        <section className="nhsn-link__facility-section">
          <header>
            <h2>{t('facilityDetails.facilityHeading')}</h2>
            <p className="nhsn-link__facility-muted">{t('facilityDetails.facilitySubtitle')}</p>
          </header>
          <div className="nhsn-link__facility-card">
            <LuBuilding2 size={18} className="nhsn-link__facility-card-icon" aria-hidden="true" focusable="false" />
            <span className="nhsn-link__facility-card-text">
              <span className="nhsn-link__facility-muted">{t('facilityDetails.facilityName')}</span>
              <b>{user.facilityName}</b>
            </span>
          </div>
          <Select
            id={timeZone.id}
            label={t('facilityDetails.timeZoneLabel')}
            placeholder={t('facility.timeZone.placeholder')}
            options={(timezones ?? []).map(zone => ({value: zone.id, label: zone.displayName}))}
            value={timeZone.value ?? ''}
            onChange={timeZone.onCommit}
            onBlur={timeZone.onBlur}
            error={timeZone.error ?? (timezonesFailed ? t('facility.timeZone.loadFailed') : undefined)}
            hint={t('facilityDetails.timeZoneHint')}
            required
            width="min(100%, 520px)"
          />
        </section>

        <section className="nhsn-link__facility-section">
          <header>
            <h2>{t('facilityDetails.planHeading')}</h2>
            <p className="nhsn-link__facility-muted">
              {t('facilityDetails.planSubtitle')} <InfoIcon text={t('facilityDetails.planTip')} />
            </p>
          </header>

          {plan.isError && (
            <Alert tone="warning" title={t('facility.dmrp.unavailableTitle')}>
              <Button label={t('facility.dmrp.retry')} variant={BUTTON_VARIANT.OUTLINE} iconRight={null} onClick={() => void plan.refetch()} />
            </Alert>
          )}
          {!plan.isPending && !plan.isError && !planShown && (
            <Alert tone="info" title={t('facility.dmrp.unavailableTitle')} body={t('facility.dmrp.unavailableBody')} />
          )}
          {plan.data && planShown && <ReportingPlanTable plan={plan.data} />}

          {acknowledged ? (
            <div className="nhsn-link__facility-approved" role="status">
              <LuCheck size={18} className="nhsn-link__facility-approved-icon" aria-hidden="true" focusable="false" />
              <span className="nhsn-link__facility-approved-text">
                <strong>{t('facilityDetails.approved')}</strong>
                <span className="nhsn-link__facility-muted">
                  {approvedAt && `${t('facilityDetails.approvedAt', {when: formatApprovedAt(approvedAt)})} `}
                  {t('facilityDetails.approvedNote')}
                </span>
              </span>
              <button
                type="button"
                className="nhsn-link__facility-btn nhsn-link__facility-btn--withdraw nhsn-link__facility-btn--sm"
                onClick={() => setAcknowledged(false)}>
                <LuRefreshCw size={18} aria-hidden="true" focusable="false" />
                {t('facilityDetails.withdraw')}
              </button>
            </div>
          ) : (
            <div className="nhsn-link__facility-actions">
              <button
                type="button"
                className="nhsn-link__facility-btn nhsn-link__facility-btn--secondary"
                disabled={!planShown}
                onClick={() => setAcknowledged(true)}>
                <LuCheck size={18} aria-hidden="true" focusable="false" />
                {t('facilityDetails.approve')}
              </button>
              <button type="button" className="nhsn-link__facility-btn nhsn-link__facility-btn--tertiary nhsn-link__facility-btn--sm" onClick={() => setHelpOpen(true)}>
                <LuCircleHelp size={18} aria-hidden="true" focusable="false" />
                {t('facility.dmrp.inaccurateQuestion')}
              </button>
            </div>
          )}
        </section>

        <StepActions saving={kind === AUTOSAVE_STATUS.saving}>
          <button type="button" className="nhsn-link__facility-btn nhsn-link__facility-btn--secondary" onClick={() => goTo(ROUTE_ID.DASHBOARD)}>
            <LuArrowLeft size={18} aria-hidden="true" focusable="false" />
            {t('facility.previous')}
          </button>
          <span className="nhsn-link__facility-grow" />
          {complete && (
            <span className="nhsn-link__facility-done">
              <LuCheck size={14} aria-hidden="true" focusable="false" />
              {t('facility.saved.complete')}
            </span>
          )}
          <button type="button" className="nhsn-link__facility-btn nhsn-link__facility-btn--primary" disabled={!canContinue} onClick={() => goTo(ROUTE_ID.SERVER)}>
            <LuArrowRight size={18} aria-hidden="true" focusable="false" />
            {t('facility.next')}
          </button>
        </StepActions>
      </main>

      <Dialog open={helpOpen} title={t('facilityDetails.helpTitle')} closeLabel={t('common:actions.close')} onClose={() => setHelpOpen(false)}>
        <p>{t('facilityDetails.helpBody1')}</p>
        <p>{t('facilityDetails.helpBody2')}</p>
      </Dialog>
    </div>
  );
}

/** Just the icon; the text shows as a tooltip on hover or keyboard focus. */
function InfoIcon({text}: {text: string}) {
  const tipId = useId();
  return (
    <span className="nhsn-link__facility-info" tabIndex={0} role="img" aria-label={text} aria-describedby={tipId}>
      <LuInfo size={18} aria-hidden="true" focusable="false" />
      <span id={tipId} role="tooltip" className="nhsn-link__facility-info-tip">
        {text}
      </span>
    </span>
  );
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'] as const;

/** "18 Dec, 14:05", as the design prints a time. */
function formatApprovedAt(date: Date): string {
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${date.getDate()} ${MONTHS[date.getMonth()]}, ${pad(date.getHours())}:${pad(date.getMinutes())}`;
}
