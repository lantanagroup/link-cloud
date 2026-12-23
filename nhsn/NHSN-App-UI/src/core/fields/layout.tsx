import type {ReactNode} from 'react';
import {FieldWrapper} from '@progress/kendo-react-form';
import {Error as KendoError, Hint, Label} from '@progress/kendo-react-labels';
import {Icon} from './Icon';
import {describedBy} from './fieldProps';
import type {FieldNote, FieldNoteTone} from '../shared/appConstants';
import {
  FIELD_ID_SUFFIX,
  FIELD_NOTE_ICON_SIZE,
  FIELD_NOTE_TONE_CLASS,
  FIELD_NOTE_TONE_ICON,
  ICON_NAME
} from '../shared/appConstants';

/** The design's required asterisk after a label or legend. Hidden from screen readers, which hear `required` on the control. */
export function RequiredMark() {
  return (
    <span className="nhsn-link__ds-required" aria-hidden="true">
      *
    </span>
  );
}

export interface FieldMessageProps {
  /** `null` is an error. */
  tone: FieldNoteTone | null;
  /** Already translated. */
  text: string;
}

/** The icon and text under a field: an error, or a note such as "Located · 18 patients". */
export function FieldMessage({tone, text}: FieldMessageProps) {
  return (
    <span className={`nhsn-link__ds-field-message ${tone ? FIELD_NOTE_TONE_CLASS[tone] : 'nhsn-link__ds-field-message--error'}`}>
      <Icon name={tone ? FIELD_NOTE_TONE_ICON[tone] : ICON_NAME.CLOSE} size={FIELD_NOTE_ICON_SIZE} />
      <span>{text}</span>
    </span>
  );
}

export interface FieldErrorProps {
  /** The id the control's `aria-describedby` points at. */
  id: string;
  /** Already resolved by the caller. */
  text: string;
  className: string;
}

/** A control's error in the Kendo `Error` markup, as the package's fields show it. */
export function FieldError({id, text, className}: FieldErrorProps) {
  return (
    <KendoError id={id} className={className}>
      <FieldMessage tone={null} text={text} />
    </KendoError>
  );
}

export interface FieldFrameProps {
  /** The control's id; the label, hint and message ids are built from it. */
  id: string;
  /** Already translated. */
  label: string;
  required: boolean;
  optional?: string;
  /** Keeps the label for screen readers only, for a field in a row that shares one heading. */
  hideLabel?: boolean;
  /** A Tooltip shown beside the label. */
  info?: ReactNode;
  hint?: string;
  error?: string;
  note?: FieldNote;
  /** Under the message, for a counter or the actions of a multi-line field. */
  footer?: ReactNode;
  children: ReactNode;
}

/**
 * The label, hint and message around one control, in the package's Kendo markup
 * (`FieldWrapper`, `Label`, `Hint`, `Error`). The package's `MistFormLabel` is not
 * used because its red Tabler asterisk is not the design's required mark.
 */
export function FieldFrame({id, label, required, optional, hideLabel = false, info, hint, error, note, footer, children}: FieldFrameProps) {
  return (
    <FieldWrapper className="nhsn-link__ds-field">
      <div className={hideLabel ? 'nhsn-link__visually-hidden' : 'nhsn-link__ds-field-label-row'}>
        <Label id={`${id}${FIELD_ID_SUFFIX.LABEL}`} editorId={id} editorValid={!error} className="nhsn-link__ds-field-label">
          {label}
          {required && <RequiredMark />}
          {optional && <span className="nhsn-link__ds-field-optional">{optional}</span>}
        </Label>
        {info}
      </div>
      {hint && (
        <Hint id={`${id}${FIELD_ID_SUFFIX.HINT}`} className="nhsn-link__ds-field-hint">
          {hint}
        </Hint>
      )}
      {children}
      {error ? (
        <FieldError id={`${id}${FIELD_ID_SUFFIX.MESSAGE}`} text={error} className="nhsn-link__ds-field-error" />
      ) : (
        note && (
          <div id={`${id}${FIELD_ID_SUFFIX.MESSAGE}`}>
            <FieldMessage tone={note.tone} text={note.text} />
          </div>
        )
      )}
      {footer}
    </FieldWrapper>
  );
}

/** The `aria-describedby` for a control framed by `FieldFrame`, plus any ids of its own. */
export function fieldDescribedBy(
  id: string,
  {hint, error, note}: Pick<FieldFrameProps, 'hint' | 'error' | 'note'>,
  ...extra: Array<string | false | undefined>
): string | undefined {
  return describedBy(hint && `${id}${FIELD_ID_SUFFIX.HINT}`, Boolean(error || note) && `${id}${FIELD_ID_SUFFIX.MESSAGE}`, ...extra);
}

export interface GroupFrameProps {
  /** Built with `useId`; the hint and message ids are built from it. */
  id: string;
  /** Already translated. Names the group. */
  legend: string;
  legendHidden?: boolean;
  required: boolean;
  optional?: string;
  /** A Tooltip shown beside the legend. */
  info?: ReactNode;
  hint?: string;
  error?: string;
  note?: FieldNote;
  children: ReactNode;
}

/** A fieldset and legend around a set of options (radios, chips), with the same hint and message as `FieldFrame`. */
export function GroupFrame({id, legend, legendHidden = false, required, optional, info, hint, error, note, children}: GroupFrameProps) {
  const hintId = `${id}${FIELD_ID_SUFFIX.HINT}`;
  const messageId = `${id}${FIELD_ID_SUFFIX.MESSAGE}`;
  const message = error ? {tone: null, text: error} : note;

  return (
    <fieldset
      className="nhsn-link__ds-field"
      aria-invalid={Boolean(error) || undefined}
      aria-describedby={describedBy(Boolean(hint) && hintId, Boolean(message) && messageId)}>
      <legend className={legendHidden ? 'nhsn-link__visually-hidden' : 'nhsn-link__ds-field-label-row'}>
        <span className="nhsn-link__ds-field-label">
          {legend}
          {required && <RequiredMark />}
          {optional && <span className="nhsn-link__ds-field-optional">{optional}</span>}
        </span>
        {info}
      </legend>
      {hint && (
        <p id={hintId} className="nhsn-link__ds-field-hint">
          {hint}
        </p>
      )}
      {children}
      {message && (
        <div id={messageId}>
          <FieldMessage tone={message.tone} text={message.text} />
        </div>
      )}
    </fieldset>
  );
}
