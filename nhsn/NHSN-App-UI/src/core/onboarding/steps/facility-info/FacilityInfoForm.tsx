import {useEffect, useRef, useState} from 'react';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {FacilityTaskValues, OnboardingTaskState, ReportingPlan, UserInfoResponse} from '../../../api/contracts';
import {Alert, Button, Chip, Dialog, Icon, PageHeader, Section, Select, Tooltip} from '../../../fields';
import {useHelp} from '../../../help';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {ARIA_HAS_POPUP, CHIP_TONE, ICON_NAME, BUTTON_SIZE, BUTTON_VARIANT, ONBOARDING_TASKS_QUERY_KEY, TASK_KEY} from '../../../shared/appConstants';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {hasFormatErrors, isCheckComplete} from '../../tasks/taskCheck';
import {useTaskForm} from '../../tasks/useTaskForm';
import {useTaskFooter} from '../../TaskFooterHost';
import {taskOverline} from '../../taskSteps';
import {LEARN_TOPIC} from '../dashboard/constants';
import {LearnMoreDialog} from '../dashboard/LearnMoreDialog';
import type {LearnTopic} from '../dashboard/types';
import {FACILITY_FIELD} from './validate';
import {BlockedTaskList} from './BlockedTaskList';
import {buildSamplePlan, FACILITY_TASK, WHO_ICON_SIZE, FACILITY_STATUS, FACILITY_STATUS_CHIP, isSamplePlanEnabled} from './facilityInfo.constants';
import type {FacilityStatus} from './facilityInfo.constants';
import {SaveChangesDialog} from './SaveChangesDialog';
import {ReportingPlanTable} from './ReportingPlanTable';
import './FacilityInfoScreen.css';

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

export function FacilityInfoForm({user, initialValues, rowVersion, timezones, timezonesFailed, plan, onReload}: FacilityInfoFormProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const queryClient = useQueryClient();
  const {navigate, navigating} = useRouter();
  const {notifySuccess} = useNotifications();
  const [helpOpen, setHelpOpen] = useState(false);
  const [learnTopic, setLearnTopic] = useState<LearnTopic | null>(null);
  const help = useHelp();
  const [approvedAt, setApprovedAt] = useState<Date | null>(null);

  const tasks = useQuery({
    queryKey: ONBOARDING_TASKS_QUERY_KEY,
    queryFn: () => api.getOnboardingTasks()
  });
  const savedStatus = tasks.data?.find(state => state.key === FACILITY_TASK)?.status;

  const form = useTaskForm({
    facilityId: user.facilityId ?? '',
    task: FACILITY_TASK,
    initialValues,
    rowVersion,
    onSaved: (saved: OnboardingTaskState[]) => queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, saved)
  });
  const {kind} = form.autosave.status;
  const [baseline, setBaseline] = useState<FacilityTaskValues | null | undefined>(undefined);
  const [asking, setAsking] = useState(false);
  const [answering, setAnswering] = useState(false);
  const [discarding, setDiscarding] = useState(false);
  const answer = useRef<((left: boolean) => void) | null>(null);
  useEffect(() => {
    if (baseline === undefined && tasks.data) {
      setBaseline(savedStatus === 'Complete' ? initialValues : null);
    }
  }, [baseline, tasks.data, savedStatus, initialValues]);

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

  // Every way off the page runs this: the footer, the sidebar, the header and the host.
  const leave = () => {
    if (!editing || stuck) {
      return form.leave();
    }
    setAsking(true);
    return new Promise<boolean>(resolve => {
      answer.current = resolve;
    });
  };
  useLeaveGuard(leave, isUnsaved(kind), () => answer.current !== null);
  const goTo = (id: typeof ROUTE_ID.DASHBOARD | typeof ROUTE_ID.SERVER) => void navigate({to: {id}});

  useTaskFooter(
    {
      previousLabel: t('facility.previous'),
      previousDisabled: navigating,
      nextLabel: t('facility.next'),
      nextDisabled: !canContinue || navigating,
      remaining: canContinue ? 0 : itemsLeft,
      remainingDetail: remainingNote,
      busy: kind === AUTOSAVE_STATUS.saving,
      pendingLabel: null,
      edited: false,
      doneLabel: canContinue ? t('facility.saved.complete') : null
    },
    {
      onPrevious: () => goTo(ROUTE_ID.DASHBOARD),
      onNext: () => goTo(ROUTE_ID.SERVER),
      onShowIssues: showMe
    }
  );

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
  const settle = (left: boolean) => {
    const resolve = answer.current;
    answer.current = null;
    resolve?.(left);
    // Closed a tick later, once the router has re-enabled the buttons, so the dialog can give focus back.
    window.setTimeout(() => {
      setAsking(false);
      setAnswering(false);
    });
  };
  const keepEditing = () => {
    if (!answering) {
      settle(false);
    }
  };
  const discardAndLeave = () => {
    setAnswering(true);
    restoreBaseline();
    setDiscarding(true);
    notifySuccess(t('facilityDetails.editing.discarded'));
  };
  const saveAndLeave = async () => {
    setAnswering(true);
    const left = await form.leave();
    if (left) {
      setBaseline(canContinue ? form.values : null);
      notifySuccess(
        t(canContinue ? 'facilityDetails.editing.saved' : 'facilityDetails.editing.savedIncomplete', {task: t('dashboard.tasks.facility')})
      );
    }
    settle(left);
  };
  // Saves the restored value only once it has rendered.
  useEffect(() => {
    if (discarding && !editing) {
      setDiscarding(false);
      void form.leave().then(settle);
    }
  }, [discarding, editing]);
  // The screen can close under the question (browser Back); the router must not be left waiting.
  useEffect(() => () => answer.current?.(false), []);

  return (
    <div className="nhsn-link__facility" ref={form.rootRef as React.RefObject<HTMLDivElement>}>
      <main className="nhsn-link__task-page">
        <PageHeader
          overline={taskOverline(t, TASK_KEY.FACILITY)}
          title={t('steps.facilityInfo')}
          status={{status: FACILITY_STATUS_CHIP[status].status, label: t(FACILITY_STATUS_CHIP[status].labelKey, {count: errorCount})}}
          description={t('facilityDetails.subtitle')}
          finish={{
            label: t('facilityDetails.whatFinishes'),
            content: (
              <>
                <p>
                  <b>{t('facilityDetails.doneWhenLabel')}</b> {t('facilityDetails.doneWhen')}
                </p>
                <p>
                  <b>{t('facilityDetails.whoCanHelpLabel')}</b> {t('facilityDetails.whoCanHelp')}
                </p>
                <p className="nhsn-link__facility-learn">
                  <Button
                    label={`${t('facilityDetails.learnMorePrefix')} ${t('facilityDetails.learnMoreExperts')}`}
                    variant={BUTTON_VARIANT.TERTIARY}
                    size={BUTTON_SIZE.SM}
                    iconLeft={ICON_NAME.INFO}
                    iconRight={null}
                    ariaHasPopup={ARIA_HAS_POPUP.DIALOG}
                    onClick={() => setLearnTopic(LEARN_TOPIC.EXPERTS)}
                  />
                </p>
              </>
            )
          }}
          experts={
            <span className="nhsn-link__facility-who">
              <Chip tone={CHIP_TONE.NEUTRAL} icon={ICON_NAME.USER} iconSize={WHO_ICON_SIZE} label={t('facilityDetails.supportYou')} />
            </span>
          }
        />

        {stuck && (
          <Alert tone="warning" title={t(AUTOSAVE_STATUS_LABEL_KEYS[kind])}>
            {kind === AUTOSAVE_STATUS.conflict && (
              <Button label={t('tasks.autosave.reload')} variant={BUTTON_VARIANT.SECONDARY} iconRight={null} onClick={onReload} />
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
                variant={BUTTON_VARIANT.SECONDARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.REFRESH}
                iconRight={null}
                onClick={undoEdits}
              />
            </Alert>
          </div>
        )}

        <Section title={t('facilityDetails.facilityHeading')} description={t('facilityDetails.facilitySubtitle')}>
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
        </Section>

        <Section
          title={t('facilityDetails.planHeading')}
          description={t('facilityDetails.planSubtitle')}
          info={<Tooltip label={t('facilityDetails.planTipLabel')} text={t('facilityDetails.planTip')} />}>

          {plan.isError && (
            <Alert tone="warning" title={t('facility.dmrp.unavailableTitle')}>
              <Button
                label={t('facility.dmrp.retry')}
                variant={BUTTON_VARIANT.SECONDARY}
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
                variant={BUTTON_VARIANT.SECONDARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.REFRESH}
                iconRight={null}
                onClick={() => setAcknowledged(false)}
              />
            </div>
          ) : (
            <div className="nhsn-link__facility-actions">
              <Button
                label={t('facilityDetails.approve')}
                variant={BUTTON_VARIANT.SECONDARY}
                iconLeft={ICON_NAME.CHECK}
                iconRight={null}
                disabled={!planShown}
                onClick={() => setAcknowledged(true)}
              />
              <Button
                label={t('facility.dmrp.inaccurateQuestion')}
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={ICON_NAME.HELP}
                iconRight={null}
                onClick={() => setHelpOpen(true)}
              />
            </div>
          )}
        </Section>
      </main>

      <SaveChangesDialog
        open={asking}
        complete={canContinue}
        busy={answering}
        onKeepEditing={keepEditing}
        onDiscard={discardAndLeave}
        onSave={() => void saveAndLeave()}
      />
      <LearnMoreDialog
        topic={learnTopic}
        onClose={() => setLearnTopic(null)}
        onMoreHelp={() => {
          setLearnTopic(null);
          help.open({step: 1});
        }}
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
