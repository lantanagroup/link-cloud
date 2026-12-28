import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {CensusListKey, EhrVendor, OnboardingTaskDetail, OnboardingTaskState} from '../../../api/contracts';
import {Alert, Chip, GroupFrame, Link, PageHeader, Section, TextField, Tooltip} from '../../../fields';
import {ROUTE_ID, type RouteId} from '../../../routing/constants';
import {useLeaveGuard, useRouter} from '../../../routing/RouterProvider';
import {ALERT_TONE, CHIP_TONE, ICON_NAME, LINK_VARIANT, TASK_COMPLETE} from '../../../shared/appConstants';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {useTaskFooter} from '../../TaskFooterHost';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isUnsaved} from '../../tasks/constants';
import {EditingBanner} from '../../tasks/EditingBanner';
import {ExpertsDialog} from '../../tasks/ExpertsDialog';
import {TaskWorksheetActions} from '../../tasks/TaskWorksheetActions';
import {isCheckComplete} from '../../tasks/taskCheck';
import {useTaskForm} from '../../tasks/useTaskForm';
import {headerStatus} from '../../tasks/headerStatus';
import {
  CENSUS_ANSWER,
  FREQUENCY_MESSAGE_VALUES,
  frequencyPartPath,
  listIdPath,
  listKeysIn,
  POI_DEPENDENTS,
  POI_FIELD,
  POI_LIST_GROUPS,
  POI_STEP,
  POI_TASK
} from './constants';
import {poiErrorKey} from './errorMessage';
import {CensusResults} from './CensusResults';
import {CensusAcknowledgement} from './CensusAcknowledgement';
import {CensusSection} from './CensusSection';
import {FrequencyFields} from './FrequencyFields';
import {initialPullOutcome, outcomeFromResponse, pullKey, type PullOutcome} from './censusPull';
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
  onDownloadWorksheet?: () => void;
  onUploadWorksheet?: () => void;
}

export function PoiStep({facilityId, vendor, task, onSaved, onMoreInHelp, onDownloadWorksheet, onUploadWorksheet}: PoiStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const [expertsOpen, setExpertsOpen] = useState(false);
  const [taskStatus, setTaskStatus] = useState(task.status);
  const [frequencyDraft, setFrequencyDraft] = useState<FrequencyDraft>({});
  const client = useApiClient();
  const {notifySuccess} = useNotifications();
  const [lastPull, setLastPull] = useState<PullOutcome | null>(() => initialPullOutcome(task));
  const [pulling, setPulling] = useState(false);
  const [lastReview, setLastReview] = useState<ReviewOutcome | null>(() => initialReviewOutcome(task));
  const [reviewing, setReviewing] = useState(false);
  const [reviewFailed, setReviewFailed] = useState(false);
  const [completedValues, setCompletedValues] = useState(() => (task.status === TASK_COMPLETE ? task.values : null));

  const form = useTaskForm({
    facilityId,
    task: POI_TASK,
    initialValues: task.values,
    rowVersion: task.rowVersion,
    onSaved: tasks => {
      const saved = tasks.find(state => state.key === POI_TASK);
      if (saved) {
        setTaskStatus(saved.status);
      }
      onSaved(tasks);
    },
    screenErrors: frequencyScreenErrors(frequencyDraft),
    errorMessage: (path, code) => {
      const key = poiErrorKey(path, code);
      return key && t(key, FREQUENCY_MESSAGE_VALUES);
    }
  });
  const status = form.autosave.status.kind;
  useLeaveGuard(form.leave, isUnsaved(status));
  const issues = new Set([...Object.keys(form.check.errors), ...form.check.missing]).size;
  const settled = status === AUTOSAVE_STATUS.saved || status === AUTOSAVE_STATUS.pending || status === AUTOSAVE_STATUS.saving;
  const valuesKey = pullKey(form.values);
  const pull = lastPull?.valuesKey === valuesKey ? lastPull : null;
  const failedListKey = pull && !pull.allListsFound && !pull.requestFailed ? pull.failedListKey : undefined;
  const review = lastReview?.valuesKey === valuesKey ? lastReview : null;
  const pullFound = pull?.allListsFound === true;
  const ready = isCheckComplete(form.check) && pullFound && review?.answer === CENSUS_ANSWER.VALID;
  const edited = completedValues !== null && pullKey(completedValues) !== valuesKey;
  const {labelKey: statusLabelKey, ...statusChip} = headerStatus({taskStatus, edited, ready, errorCount: Object.keys(form.check.errors).length});

  const frequency = form.field(POI_FIELD.FREQUENCY);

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

  const answerReview = async (answer: ReviewAnswer) => {
    setReviewing(true);
    setReviewFailed(false);
    try {
      const response = await form.autosave.runEvidenceAction(rowVersion => client.reviewCensus(answer, rowVersion));
      if (response) {
        setLastReview({valuesKey, answer});
        if (answer === CENSUS_ANSWER.VALID) {
          setCompletedValues(form.values);
          notifySuccess(t('poi.review.doneToast'));
        }
      }
    } catch {
      setReviewFailed(true);
    } finally {
      setReviewing(false);
    }
  };

  const undoChanges = () => {
    if (completedValues) {
      setFrequencyDraft({});
      form.update(POI_FIELD.LIST_IDS, current => ({...current, patientListIds: completedValues.patientListIds}));
      form.update(POI_FIELD.FREQUENCY, current => ({...current, acquisitionFrequency: completedValues.acquisitionFrequency}));
      notifySuccess(t('poi.edit.undone'));
    }
  };

  const goTo = async (id: RouteId) => {
    if (await form.leave()) {
      void navigate({to: {id}});
    }
  };

  useTaskFooter(
    {
      previousLabel: t('poi.previous'),
      nextLabel: t('tasks.page.backToHome'),
      nextDisabled: false,
      remaining: issues,
      pendingLabel: pullFound ? (review ? null : t('poi.footer.review')) : t('poi.footer.validate'),
      edited,
      doneLabel: ready ? t('poi.footer.complete') : null
    },
    {
      onPrevious: () => void goTo(ROUTE_ID.ENCOUNTER),
      onNext: () => (issues > 0 ? form.showIssues() : void goTo(ROUTE_ID.DASHBOARD)),
      onShowIssues: form.showIssues
    }
  );

  return (
    <div className="nhsn-link__task-screen">
      <div className="nhsn-link__task-page">
        <PageHeader
          title={t('dashboard.tasks.poi')}
          overline={t('tasks.page.overline', {step: POI_STEP, title: t(`dashboard.steps.${POI_STEP}.title`)})}
          description={t('help.tasks.poi.lead')}
          status={{...statusChip, label: t(statusLabelKey)}}
          worksheetActions={<TaskWorksheetActions onDownload={onDownloadWorksheet} onUpload={onUploadWorksheet} />}
          experts={<Chip tone={CHIP_TONE.EXPERT} icon={ICON_NAME.EXPERT_IT_EHR} label={t('help.expertsView.it.name')} />}
          finish={{
            label: t('tasks.finish.label'),
            content: (
              <>
                <p>
                  <strong>{t('tasks.finish.doneWhen')}</strong> {t('help.tasks.poi.done')}
                </p>
                <p>
                  <strong>{t('tasks.finish.whoCanHelp')}</strong> {t('help.tasks.poi.who')}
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

          <FrequencyFields
            duration={frequency.value}
            draft={frequencyDraft}
            onChange={changeFrequency}
            onBlur={frequency.onBlur}
            error={frequency.error}
            partErrors={{hours: form.error(frequencyPartPath('hours')), minutes: form.error(frequencyPartPath('minutes'))}}
          />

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
                saving={reviewing}
                failed={reviewFailed}
                unavailableReason={pullFound ? undefined : t('poi.review.unavailable')}
                confirmed={t('poi.review.confirmed')}
                onChange={checked => void answerReview(checked ? CENSUS_ANSWER.VALID : CENSUS_ANSWER.DOES_NOT_MATCH)}
              />
            )}
          </CensusSection>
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
