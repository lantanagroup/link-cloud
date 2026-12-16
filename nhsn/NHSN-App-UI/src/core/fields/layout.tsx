import React from 'react';
import {useTranslation} from 'react-i18next';
import {
  FormSection,
  MessageContainer,
  NHSNLoadingIndicator,
  NoData,
  PageHeader,
  RequiredFieldNotice,
  TbAsterisk
} from '@nhsn/nhsn-react-core';

export interface StepActionsProps {
  children: React.ReactNode;
  saving?: boolean;
}

/** The Back/Continue row every step ends with. */
export function StepActions({children, saving}: StepActionsProps) {
  return (
    <div className="nhsn-link__step-actions" aria-busy={saving || undefined}>
      {children}
    </div>
  );
}

export interface InlineSpinnerProps {
  /** Already translated. Announced while the action is running. */
  label: string;
}

/** Small inline "action running" affordance - distinct from the full-panel `NHSNLoadingIndicator`. */
export function InlineSpinner({label}: InlineSpinnerProps) {
  return (
    <span className="nhsn-link__inline-spinner" role="status">
      <span className="nhsn-link__inline-spinner-dial" aria-hidden="true" />
      <span className="nhsn-link__inline-spinner-label">{label}</span>
    </span>
  );
}

/**
 * Required-field marker for a hand-rolled label - a group heading or custom
 * field (ChipMultiSelect, PatientSelection's patient-id picker, a step's own
 * label) that isn't one Kendo field's own label, so it never goes through
 * MistFormLabel (which renders this same icon automatically whenever a Kendo
 * field is `required`). The single place `size`/`strokeWidth` are set for
 * every hand-rolled marker in the app, so they stay in lockstep with each
 * other without each call site repeating the numbers.
 */
export function RequiredAsterisk() {
  return <TbAsterisk aria-hidden="true" className="nhsn-link__required-asterisk" color="red" size={8} strokeWidth={3} />;
}

export function NewTabAnnouncement({id}: {id?: string}) {
  const {t} = useTranslation('common');
  return (
    <span id={id} className="nhsn-link__visually-hidden">
      {' '}
      {t('a11y.opensInNewTab')}
    </span>
  );
}

// NVDA tries to pronounce these as words instead of spelling them out ("sloc",
// "poi" like the food). Extend this map if another short-form starts doing
// the same thing.
const ACRONYM_SPELLINGS: Record<string, string> = {
  HSLOC: 'H S L O C',
  POI: 'P O I',
  EHR: 'E H R'
};
const ACRONYM_PATTERN = new RegExp(`\\b(${Object.keys(ACRONYM_SPELLINGS).join('|')})\\b`, 'g');

/**
 * Wraps any HSLOC/POI in already-translated text so it's spelled out letter
 * by letter instead of mispronounced as a word, leaving the visible text
 * exactly as translated.
 */
export function AcronymText({children}: {children: string}) {
  return (
    <>
      {children.split(ACRONYM_PATTERN).map((part, index) =>
        ACRONYM_SPELLINGS[part] ? (
          <React.Fragment key={index}>
            <span aria-hidden="true">{part}</span>
            <span className="nhsn-link__visually-hidden">{ACRONYM_SPELLINGS[part]}</span>
          </React.Fragment>
        ) : (
          part
        )
      )}
    </>
  );
}

export function acronymTitle(node: React.ReactNode): string {
  return node as unknown as string;
}

export function acronymLabel(text: string): string {
  return text.replace(ACRONYM_PATTERN, match => ACRONYM_SPELLINGS[match] ?? match);
}

export function HeadingPause({children}: {children: React.ReactNode}) {
  return (
    <>
      {children}
      <span className="nhsn-link__visually-hidden">.</span>
    </>
  );
}

export interface SidePanelLayoutProps {
  children: React.ReactNode;
}

/**
 * Places a step's main content beside an optional SidePanel. Pass the step's
 * card as the first child and, conditionally, a SidePanel as the second -
 * omit the SidePanel entirely when there's nothing to preview yet.
 */
export function SidePanelLayout({children}: SidePanelLayoutProps) {
  return <div className="nhsn-link__side-panel-layout">{children}</div>;
}

export interface SidePanelProps {
  children: React.ReactNode;
}

/** The blue-bordered detail/results panel that docks beside a step's main card. */
export function SidePanel({children}: SidePanelProps) {
  return <aside className="nhsn-link__side-panel">{children}</aside>;
}

export {FormSection, MessageContainer, NHSNLoadingIndicator, NoData, PageHeader, RequiredFieldNotice};
