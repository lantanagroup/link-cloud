import {useQueryClient} from '@tanstack/react-query';
import {useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {CensusListKey, EhrVendor, OnboardingTaskDetail, OnboardingTaskState, SftpCredentials} from '../../../api/contracts';
import {Alert, Chip, GroupFrame, Link, PageHeader, Section, TextField, Tooltip} from '../../../fields';
import {ROUTE_ID, type RouteId} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {ALERT_TONE, CHIP_TONE, ICON_NAME, LINK_VARIANT, ONBOARDING_TASKS_QUERY_KEY, TASK_COMPLETE, TASK_IN_PROGRESS, TASK_KEY, WORKSHEET_DOWNLOAD} from '../../../shared/appConstants';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {sha256Hex} from '../../../shared/sha256Hex';
import {useTaskFooter} from '../../TaskFooterHost';
import {useNextTask} from '../../useNextTask';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {EditingBanner} from '../../tasks/EditingBanner';
import {useFocusAfterUndo} from '../../tasks/useFocusAfterUndo';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {TaskWorksheetActions} from '../../tasks/TaskWorksheetActions';
import {isCheckComplete} from '../../tasks/taskCheck';
import {useTaskForm} from '../../tasks/useTaskForm';
import {headerStatus} from '../../tasks/headerStatus';
import {
  CENSUS_ANSWER,
  CERNER_VENDOR,
  FREQUENCY_MESSAGE_VALUES,
  frequencyPartPath,
  listIdPath,
  listKeysIn,
  POI_DEPENDENTS,
  POI_FIELD,
  POI_LIST_GROUPS,
  POI_STEP,
  POI_TASK,
  SFTP_DEFAULT_PORT
} from './constants';
import {poiErrorKey} from './errorMessage';
import {CensusResults} from './CensusResults';
import {CensusAcknowledgement} from './CensusAcknowledgement';
import {CensusSection} from './CensusSection';
import {CernerCensusSection} from './CernerCensusSection';
import {FrequencyFields} from './FrequencyFields';
import {SftpLocationFields} from './SftpLocationFields';
import {changeSftpPort, sftpScreenErrors, type PortDraft} from './sftpPort';
import {initialPullOutcome, outcomeFromCernerResponse, outcomeFromResponse, pullKey, type PullOutcome} from './censusPull';
import {initialReviewOutcome, type ReviewAnswer, type ReviewOutcome} from './reviewOutcome';
import {frequencyScreenErrors, type FrequencyDraft} from './frequency';
import '../../tasks/TaskScreen.css';
import './PoiStep.css';

export interface PoiStepProps {
  facilityId: string;
  vendor?: EhrVendor;
  task: OnboardingTaskDetail<typeof POI_TASK>;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  onMoreInHelp?: () => void;
  onUploadWorksheet?: () => void;
}

export function PoiStep({facilityId, vendor, task, onSaved, onMoreInHelp, onUploadWorksheet}: PoiStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const [expertsOpen, setExpertsOpen] = useState(false);
  const [taskStatus, setTaskStatus] = useState(task.status);
  const [frequencyDraft, setFrequencyDraft] = useState<FrequencyDraft>({});
  const [portDraft, setPortDraft] = useState<PortDraft>(undefined);
  const client = useApiClient();
  const queryClient = useQueryClient();
  const {notifySuccess} = useNotifications();
  const [lastPull, setLastPull] = useState<PullOutcome | null>(() => initialPullOutcome(task));
  const [pulling, setPulling] = useState(false);
  const [lastReview, setLastReview] = useState<ReviewOutcome | null>(() => initialReviewOutcome(task));
  const unsentReview = useRef<(ReviewOutcome & {usernameHash?: string}) | null>(null);
  const [reviewUnsent, setReviewUnsent] = useState(false);
  const [reviewFailed, setReviewFailed] = useState(false);
  const [credentials, setCredentials] = useState<SftpCredentials>({username: '', password: ''});
  const [completedValues, setCompletedValues] = useState(() => (task.status === TASK_COMPLETE ? task.values : null));

  const form = useTaskForm({
    facilityId,
    task: POI_TASK,
    initialValues:
      task.values.vendor === CERNER_VENDOR ? {...task.values, sftpPort: task.values.sftpPort ?? Number(SFTP_DEFAULT_PORT)} : task.values,
    rowVersion: task.rowVersion,
    onSaved: tasks => {
      const saved = tasks.find(state => state.key === POI_TASK);
      if (saved) {
        setTaskStatus(saved.status);
      }
      onSaved(tasks);
    },
    screenErrors: {...frequencyScreenErrors(frequencyDraft), ...sftpScreenErrors(portDraft)},
    errorMessage: (path, code) => {
      const key = poiErrorKey(path, code);
      return key && t(key, FREQUENCY_MESSAGE_VALUES);
    }
  });
  const status = form.autosave.status.kind;
  const issues = new Set([...Object.keys(form.check.errors), ...form.check.missing]).size;
  const settled = status === AUTOSAVE_STATUS.saved || status === AUTOSAVE_STATUS.pending || status === AUTOSAVE_STATUS.saving;
  const valuesKey = pullKey(form.values);
  const pull = lastPull?.valuesKey === valuesKey ? lastPull : null;
  const failedListKey = pull && !pull.allListsFound && !pull.requestFailed ? pull.failedListKey : undefined;
  const review = lastReview?.valuesKey === valuesKey ? lastReview : null;
  const pullFound = pull?.allListsFound === true;
  const ready = isCheckComplete(form.check) && pullFound && review?.answer === CENSUS_ANSWER.VALID;
  const edited = completedValues !== null && pullKey(completedValues) !== valuesKey;
  const {labelKey: statusLabelKey, ...statusChip} = headerStatus({
    taskStatus: reviewUnsent ? (ready ? TASK_COMPLETE : TASK_IN_PROGRESS) : taskStatus,
    edited,
    ready,
    errorCount: Object.keys(form.check.errors).length
  });

  const frequency = form.field(POI_FIELD.FREQUENCY);
  const credentialsGiven = credentials.username.trim() !== '' && credentials.password.trim() !== '';
  const cernerBlockedReason = isCheckComplete(form.check)
    ? credentialsGiven
      ? undefined
      : t('poi.cerner.hintCredentials')
    : t('poi.census.hintMissing', {count: issues});
  const cerner = form.values.vendor === CERNER_VENDOR;

  const changePort = (text: string) => {
    const next = changeSftpPort(text);
    setPortDraft(next.draft);
    form.update(POI_FIELD.SFTP_PORT, current => ({...current, sftpPort: next.port}));
  };

  const changeFrequency = (duration: string | undefined, draft: FrequencyDraft) => {
    setFrequencyDraft(draft);
    frequency.onChange(duration);
  };

  const setListId = (key: CensusListKey, value: string) =>
    form.update(listIdPath(key), current => ({...current, patientListIds: {...current.patientListIds, [key]: value}}));

  const runPull = async () => {
    setPulling(true);
    try {
      const response = await form.autosave.runEvidenceAction(rowVersion => client.pullCensus(rowVersion));
      if (response) {
        setLastPull(outcomeFromResponse(response, valuesKey, new Date().toISOString()));
        setLastReview(null);
        unsentReview.current = null;
        setReviewUnsent(false);
        setReviewFailed(false);
        if (response.allListsFound) {
          notifySuccess(t('poi.census.doneToast'));
        }
      }
    } catch {
      setLastPull({valuesKey, pulledOn: new Date().toISOString(), allListsFound: false, requestFailed: true});
    } finally {
      setPulling(false);
    }
  };

  const runCernerValidation = async () => {
    setPulling(true);
    try {
      const usernameHash = await sha256Hex(credentials.username);
      const response = await form.autosave.runEvidenceAction(rowVersion => client.validateCernerCensus(credentials, rowVersion));
      if (response) {
        setLastPull(outcomeFromCernerResponse(response, valuesKey, new Date().toISOString(), usernameHash));
        setLastReview(null);
        unsentReview.current = null;
        setReviewUnsent(false);
        setReviewFailed(false);
        if (response.allFilesRead) {
          notifySuccess(t('poi.cerner.doneToast'));
        }
      }
    } catch {
      setLastPull({valuesKey, pulledOn: new Date().toISOString(), allListsFound: false, requestFailed: true});
    } finally {
      setPulling(false);
    }
  };

  const changeCredentials = (next: SftpCredentials) => {
    setCredentials(next);
    setLastPull(null);
    setLastReview(null);
    if (unsentReview.current) {
      unsentReview.current = null;
      setReviewUnsent(false);
      void queryClient.invalidateQueries({queryKey: ONBOARDING_TASKS_QUERY_KEY});
    }
  };

  const answerReview = (answer: ReviewAnswer) => {
    unsentReview.current = {valuesKey, answer, usernameHash: pull?.usernameHash};
    setLastReview(unsentReview.current);
    setReviewUnsent(true);
    setReviewFailed(false);
    queryClient.setQueryData<OnboardingTaskState[]>(ONBOARDING_TASKS_QUERY_KEY, tasks =>
      tasks?.map(state => (state.key === POI_TASK ? {...state, status: answer === CENSUS_ANSWER.VALID ? TASK_COMPLETE : TASK_IN_PROGRESS} : state))
    );
    if (answer === CENSUS_ANSWER.VALID) {
      setCompletedValues(form.values);
      notifySuccess(t('poi.review.doneToast'));
    }
  };

  /** False means stay: the answer is still held here, and leaving again retries it. */
  const sendReview = async (): Promise<boolean> => {
    const unsent = unsentReview.current;
    const stopped = status === AUTOSAVE_STATUS.conflict || status === AUTOSAVE_STATUS.blocked;
    if (!unsent || unsent.valuesKey !== valuesKey || stopped) {
      return true;
    }
    unsentReview.current = null;
    try {
      if (await form.autosave.runEvidenceAction(rowVersion => client.reviewCensus(unsent.answer, rowVersion, unsent.usernameHash))) {
        setReviewUnsent(false);
        return true;
      }
    } catch {
      setReviewFailed(true);
    }
    unsentReview.current = unsent;
    return false;
  };

  /** A bad value never holds the user here: it isn't saved, and the autosave backup brings the edits back. */
  const leave = async () => {
    if (form.hasBlockingErrors) {
      if (reviewUnsent) {
        void queryClient.invalidateQueries({queryKey: ONBOARDING_TASKS_QUERY_KEY});
      }
      return true;
    }
    return (await form.leave()) && (await sendReview());
  };
  useLeaveGuard(leave, isUnsaved(status) || reviewUnsent);

  const focusAfterUndo = useFocusAfterUndo(form.rootRef);

  const undoChanges = () => {
    if (completedValues) {
      focusAfterUndo();
      setFrequencyDraft({});
      setPortDraft(undefined);
      Object.values(POI_FIELD).forEach(name => form.update(name, current => ({...current, [name]: completedValues[name]})));
      notifySuccess(t('poi.edit.undone'));
    }
  };

  const goTo = async (id: RouteId) => {
    if (await leave()) {
      void navigate({to: {id}});
    }
  };

  const {nextRoute, ...nextLabels} = useNextTask(TASK_KEY.POI, ready);

  useTaskFooter(
    {
      previousLabel: t('poi.previous'),
      ...nextLabels,
      nextDisabled: false,
      remaining: issues,
      pendingLabel: pullFound ? (review ? null : t(cerner ? 'poi.footer.acknowledge' : 'poi.footer.review')) : t('poi.footer.validate'),
      edited,
      doneLabel: ready ? t('poi.footer.complete') : null
    },
    {
      onPrevious: () => void goTo(ROUTE_ID.ENCOUNTER),
      onNext: () => void goTo(nextRoute),
      onShowIssues: form.showIssues
    }
  );

  return (
    <div className="nhsn-link__task-screen">
      <div className="nhsn-link__task-page">
        <PageHeader
          title={t('dashboard.tasks.poi')}
          overline={t('tasks.page.overline', {step: POI_STEP, title: t(`dashboard.steps.${POI_STEP}.title`)})}
          description={t(cerner ? 'help.tasks.poi.leadCerner' : 'help.tasks.poi.lead')}
          status={{...statusChip, label: t(statusLabelKey)}}
          worksheetActions={<TaskWorksheetActions worksheet={WORKSHEET_DOWNLOAD.PATIENT_OF_INTEREST} onUpload={onUploadWorksheet} />}
          experts={<Chip tone={CHIP_TONE.EXPERT} icon={ICON_NAME.EXPERT_IT_EHR} label={t('help.expertsView.it.name')} />}
          finish={{
            label: t('tasks.finish.label'),
            content: (
              <>
                <p>
                  <strong>{t('tasks.finish.doneWhen')}</strong> {t(cerner ? 'help.tasks.poi.doneCerner' : 'help.tasks.poi.done')}
                </p>
                <p>
                  <strong>{t('tasks.finish.whoCanHelp')}</strong> {t(cerner ? 'help.tasks.poi.whoCerner' : 'help.tasks.poi.who')}
                </p>
                <p>
                  <Link variant={LINK_VARIANT.INLINE} label={t('tasks.finish.learnMore')} onClick={() => setExpertsOpen(true)} />
                </p>
              </>
            )
          }}
        />

        <main className="nhsn-link__task-main" ref={form.rootRef}>
          <p role="status" className="nhsn-link__visually-hidden">
            {t(AUTOSAVE_STATUS_LABEL_KEYS[status])}
          </p>
          {edited && (
            <EditingBanner
              remaining={issues}
              pendingAction={t('poi.edit.validate')}
              complete={ready}
              dependents={POI_DEPENDENTS}
              onUndo={undoChanges}
            />
          )}
          {(status === AUTOSAVE_STATUS.conflict || status === AUTOSAVE_STATUS.blocked) && (
            <Alert tone={ALERT_TONE.DANGER} title={t(AUTOSAVE_STATUS_LABEL_KEYS[status])} />
          )}

          {cerner && (
            <SftpLocationFields
              values={form.values}
              host={form.field(POI_FIELD.SFTP_HOST)}
              directory={form.field(POI_FIELD.SFTP_DIRECTORY)}
              removeFiles={form.field(POI_FIELD.REMOVE_FILES)}
              portDraft={portDraft}
              portError={form.error(POI_FIELD.SFTP_PORT)}
              onPortChange={changePort}
              onPortBlur={() => form.touch(POI_FIELD.SFTP_PORT)}
            />
          )}

          {!cerner && (
            <Section
              title={t('poi.lists.title', {ehr: vendor ?? ''})}
              description={t('poi.lists.description')}
              info={<Tooltip label={t('server.moreAbout', {field: t('poi.lists.title', {ehr: vendor ?? ''})})} text={t('poi.lists.info')} />}>
              <div className="nhsn-link__poi-groups">
                {POI_LIST_GROUPS.map(group => (
                  <GroupFrame key={group} id={`poi-${group}`} legend={t(`poi.lists.groups.${group}`)} required={false}>
                    <div className="nhsn-link__poi-fields">
                      {listKeysIn(group).map(key => (
                        <TextField
                          key={key}
                          label={t(`poi.lists.labels.${key}`)}
                          value={form.values.patientListIds?.[key] ?? ''}
                          placeholder={t('poi.lists.placeholder')}
                          error={form.error(listIdPath(key)) ?? (key === failedListKey ? t('poi.census.fieldNotFound') : undefined)}
                          onChange={value => setListId(key, value)}
                          onBlur={() => form.touch(listIdPath(key))}
                        />
                      ))}
                    </div>
                  </GroupFrame>
                ))}
              </div>
            </Section>
          )}

          <FrequencyFields
            cerner={cerner}
            duration={frequency.value}
            draft={frequencyDraft}
            onChange={changeFrequency}
            onBlur={frequency.onBlur}
            error={frequency.error}
            partErrors={{hours: form.error(frequencyPartPath('hours')), minutes: form.error(frequencyPartPath('minutes'))}}
          />

          {cerner && (
            <CernerCensusSection
              outcome={lastPull}
              current={pull !== null}
              running={pulling}
              canRun={isCheckComplete(form.check) && settled && credentialsGiven}
              blockedReason={cernerBlockedReason}
              credentials={credentials}
              onCredentialsChange={changeCredentials}
              onRun={() => void runCernerValidation()}
              acknowledged={review?.answer === CENSUS_ANSWER.VALID}
              acknowledgeFailed={reviewFailed}
              onAcknowledge={checked => answerReview(checked ? CENSUS_ANSWER.VALID : CENSUS_ANSWER.DOES_NOT_MATCH)}
            />
          )}

          {!cerner && (
            <CensusSection
              outcome={lastPull}
              current={pull !== null}
              running={pulling}
              canRun={isCheckComplete(form.check) && settled}
              blockedReason={isCheckComplete(form.check) ? undefined : t('poi.census.hintMissing', {count: issues})}
              onRun={() => void runPull()}>
              {pull?.allListsFound && !pulling && (
                <CensusResults pulledOn={pull.pulledOn} counts={pull.counts} listIds={form.values.patientListIds ?? {}} />
              )}
              {pull && !pulling && (
                <CensusAcknowledgement
                  label={t('poi.review.acknowledge')}
                  hint={t('poi.review.hint')}
                  checked={review?.answer === CENSUS_ANSWER.VALID}
                  failed={reviewFailed}
                  unavailableReason={pullFound ? undefined : t('poi.review.unavailable')}
                  confirmed={t('poi.review.confirmed')}
                  onChange={checked => answerReview(checked ? CENSUS_ANSWER.VALID : CENSUS_ANSWER.DOES_NOT_MATCH)}
                />
              )}
            </CensusSection>
          )}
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
