import {useId, useState} from 'react';
import {useQuery} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../api/ApiClientContext';
import {Alert, Button, Select, TextField} from '../fields';
import type {SelectOption} from '../fields';
import {useNotifications} from '../notifications/NotificationProvider';
import {HELP_STEP_TASKS, I18N_NS_ONBOARDING, NEW_BUTTON_SIZE, NEW_BUTTON_VARIANT, QUERY_KEYS, TEXT_FIELD_TYPE} from '../shared/appConstants';
import {
  focusOnMount,
  HELP_TEXT,
  TICKET_CATEGORIES,
  TICKET_DEFAULT_CATEGORY,
  TICKET_DESCRIPTION_MAX,
  TICKET_DESCRIPTION_ROWS,
  TICKET_FIELD,
  TICKET_SUBJECT_MAX,
  TICKET_SUBMITTED_FIELD,
  TICKET_TASK_GENERAL
} from './constants';
import type {SubmitTicket, TicketCategory, TicketDraft, TicketField, TicketValues} from './types';
import {validateTicket} from './ticketValidation';

export interface TicketViewProps {
  draft: TicketDraft;
  /** Sends the ticket. Without it the form still validates, but Submit stays disabled and says why. */
  onSubmit?: SubmitTicket;
}

const TASK_VALUES: readonly string[] = [TICKET_TASK_GENERAL, ...Object.values(HELP_STEP_TASKS).flat()];

/** The ServiceNow ticket form: who is asking, what it is about, and what went wrong. */
export function TicketView({draft, onSubmit}: TicketViewProps) {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  const api = useApiClient();
  const {notifySuccess, notifyError} = useNotifications();
  const notConnectedId = useId();
  const user = useQuery({queryKey: [QUERY_KEYS.USER_INFO], queryFn: () => api.getUserInfo(), staleTime: Infinity});
  const {setValues, sending, setSending} = draft;
  const initialValues: TicketValues = {
    name: user.data?.name ?? '',
    email: user.data?.email ?? '',
    task: TICKET_TASK_GENERAL,
    category: TICKET_DEFAULT_CATEGORY,
    subject: '',
    description: ''
  };
  const values = draft.values ?? initialValues;
  const [touched, setTouched] = useState<ReadonlySet<TicketField>>(new Set());
  const [attempted, setAttempted] = useState(false);
  const [submitted, setSubmitted] = useState<string>();

  const errors = validateTicket(values);
  const errorFor = (field: TicketField) => {
    const code = errors[field];
    return code && (attempted || touched.has(field)) ? t(HELP_TEXT.ticketError(code)) : undefined;
  };
  const set = <K extends keyof TicketValues>(field: K, value: TicketValues[K]) =>
    setValues(current => ({...(current ?? initialValues), [field]: value}));
  const touch = (field: TicketField) => setTouched(current => new Set(current).add(field));

  const taskOptions: SelectOption[] = TASK_VALUES.map(value => ({value, label: t(HELP_TEXT.ticketTaskName(value))}));
  const categoryOptions: SelectOption<TicketCategory>[] = TICKET_CATEGORIES.map(value => ({
    value,
    label: t(HELP_TEXT.ticketCategoryName(value))
  }));

  async function submit() {
    setAttempted(true);
    if (!onSubmit || sending || Object.keys(errors).length > 0) {
      return;
    }
    setSending(true);
    try {
      const {number} = await onSubmit(values);
      notifySuccess(t(HELP_TEXT.ticketToast, {[TICKET_SUBMITTED_FIELD.NUMBER]: number}));
      setValues({...values, task: TICKET_TASK_GENERAL, subject: '', description: ''});
      setSubmitted(number);
    } catch {
      notifyError(t(HELP_TEXT.ticketSubmitFailed));
    } finally {
      setSending(false);
    }
  }

  if (submitted) {
    return (
      <div ref={focusOnMount} tabIndex={-1} className="nhsn-link__help-view">
        <Alert
          tone="success"
          title={t(HELP_TEXT.ticketSubmittedTitle, {[TICKET_SUBMITTED_FIELD.NUMBER]: submitted})}
          body={t(HELP_TEXT.ticketSubmittedBody, {[TICKET_SUBMITTED_FIELD.EMAIL]: values.email})}
        />
        <div>
          <Button
            label={t(HELP_TEXT.ticketAnother)}
            variant={NEW_BUTTON_VARIANT.SECONDARY}
            iconRight={null}
            onClick={() => {
              setSubmitted(undefined);
              setAttempted(false);
              setTouched(new Set());
            }}
          />
        </div>
      </div>
    );
  }

  return (
    <form
      className="nhsn-link__help-view"
      noValidate
      onSubmit={event => {
        event.preventDefault();
        void submit();
      }}>
      <h3 ref={focusOnMount} tabIndex={-1} className="nhsn-link__help-heading">
        {t(HELP_TEXT.ticketTitle)}
      </h3>
      <p className="nhsn-link__help-text">{t(HELP_TEXT.ticketIntro)}</p>
      <dl className="nhsn-link__help-facts">
        <div>
          <dt>{t(HELP_TEXT.ticketFacility)}</dt>
          <dd>{user.data?.facilityName ?? user.data?.facilityId}</dd>
        </div>
        <div>
          <dt>{t(HELP_TEXT.ticketEhr)}</dt>
          <dd>{user.data?.vendor ?? t(HELP_TEXT.ticketEhrNotSelected)}</dd>
        </div>
      </dl>
      <TextField
        label={t(HELP_TEXT.ticketName)}
        placeholder={t(HELP_TEXT.ticketNamePlaceholder)}
        value={values.name}
        onChange={value => set(TICKET_FIELD.NAME, value)}
        onBlur={() => touch(TICKET_FIELD.NAME)}
        error={errorFor(TICKET_FIELD.NAME)}
      />
      <TextField
        label={t(HELP_TEXT.ticketEmail)}
        placeholder={t(HELP_TEXT.ticketEmailPlaceholder)}
        type={TEXT_FIELD_TYPE.EMAIL}
        value={values.email}
        onChange={value => set(TICKET_FIELD.EMAIL, value)}
        onBlur={() => touch(TICKET_FIELD.EMAIL)}
        error={errorFor(TICKET_FIELD.EMAIL)}
      />
      <Select
        label={t(HELP_TEXT.ticketTask)}
        options={taskOptions}
        value={values.task}
        required={false}
        onChange={value => set(TICKET_FIELD.TASK, value)}
      />
      <Select
        label={t(HELP_TEXT.ticketCategory)}
        options={categoryOptions}
        value={values.category}
        required={false}
        onChange={value => set(TICKET_FIELD.CATEGORY, value)}
      />
      <TextField
        label={t(HELP_TEXT.ticketSubject)}
        placeholder={t(HELP_TEXT.ticketSubjectPlaceholder)}
        value={values.subject}
        maxLength={TICKET_SUBJECT_MAX}
        onChange={value => set(TICKET_FIELD.SUBJECT, value)}
        onBlur={() => touch(TICKET_FIELD.SUBJECT)}
        error={errorFor(TICKET_FIELD.SUBJECT)}
      />
      <TextField
        label={t(HELP_TEXT.ticketDescription)}
        placeholder={t(HELP_TEXT.ticketDescriptionPlaceholder)}
        type={TEXT_FIELD_TYPE.MULTILINE}
        rows={TICKET_DESCRIPTION_ROWS}
        value={values.description}
        maxLength={TICKET_DESCRIPTION_MAX}
        onChange={value => set(TICKET_FIELD.DESCRIPTION, value)}
        onBlur={() => touch(TICKET_FIELD.DESCRIPTION)}
        error={errorFor(TICKET_FIELD.DESCRIPTION)}
      />
      <div>
        <Button
          label={t(HELP_TEXT.ticketSubmit)}
          size={NEW_BUTTON_SIZE.MD}
          iconRight={null}
          disabled={!onSubmit || sending}
          ariaDescribedBy={onSubmit ? undefined : notConnectedId}
          onClick={() => void submit()}
        />
        {!onSubmit && (
          <p id={notConnectedId} className="nhsn-link__help-muted">
            {t(HELP_TEXT.ticketNotConnected)}
          </p>
        )}
      </div>
    </form>
  );
}
