import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import {LuArrowRight, LuCheck} from 'react-icons/lu';
import {Accordion, Button} from '../fields';
import {FAQ_IDS, GUIDANCE, HELP_STEP_TASKS, I18N_NS_ONBOARDING, NEW_BUTTON_SIZE, NEW_BUTTON_VARIANT} from '../shared/appConstants';
import {focusOnMount, GLOSSARY_TERMS, HELP_GUIDANCE_ICON_SIZE, HELP_STEP_CARD_ICON_SIZE, HELP_STEP_FIELD, HELP_STEPS, HELP_TEXT} from './constants';
import {StepResources} from './StepResources';

export interface FaqViewProps {
  initialStep?: number;
  /** Puts keyboard focus on the first heading when the view appears. */
  focusHeading?: boolean;
  onCreateTicket: () => void;
}

/** The FAQs tab: guidance for all of onboarding, help for each step, the FAQs, and a way to reach support. */
export function FaqView({initialStep, focusHeading, onCreateTicket}: FaqViewProps) {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  const [step, setStep] = useState<number | undefined>(initialStep);

  return (
    <div className="nhsn-link__help-view">
      <section className="nhsn-link__help-section">
        <h3 ref={focusHeading ? focusOnMount : undefined} tabIndex={-1} className="nhsn-link__help-heading">
          {t(HELP_TEXT.guidanceTitle)}
        </h3>
        <ul className="nhsn-link__help-guidance">
          {GUIDANCE.map(({key, icon: Glyph}) => (
            <li key={key}>
              <Glyph size={HELP_GUIDANCE_ICON_SIZE} aria-hidden="true" focusable="false" />
              <span>
                <strong>{t(HELP_TEXT.guidanceItemTitle(key))}</strong> {t(HELP_TEXT.guidanceItemText(key))}
              </span>
            </li>
          ))}
        </ul>
      </section>

      <section className="nhsn-link__help-section">
        <h3 className="nhsn-link__help-heading">{t(HELP_TEXT.stepsTitle)}</h3>
        <p className="nhsn-link__help-muted">{t(HELP_TEXT.stepsHint)}</p>
        <div className="nhsn-link__help-steps" role="group" aria-label={t(HELP_TEXT.stepsList)}>
          {HELP_STEPS.map(n => {
            const selected = step === n;
            const Glyph = selected ? LuCheck : LuArrowRight;
            return (
              <button
                key={n}
                type="button"
                className={`nhsn-link__help-step-card${selected ? ' nhsn-link__help-step-card--selected' : ''}`}
                aria-pressed={selected}
                aria-label={t(HELP_TEXT.stepCardLabel, {[HELP_STEP_FIELD.STEP]: n})}
                onClick={() => setStep(selected ? undefined : n)}>
                <span className="nhsn-link__help-step-number" aria-hidden="true">
                  {n}
                </span>
                <span className="nhsn-link__help-step-text">
                  <span className="nhsn-link__help-step-overline">
                    {t(HELP_TEXT.stepOverline, {[HELP_STEP_FIELD.STEP]: n, [HELP_STEP_FIELD.COUNT]: HELP_STEP_TASKS[n].length})}
                  </span>
                  <strong>{t(HELP_TEXT.stepTitle(n))}</strong>
                </span>
                <Glyph size={HELP_STEP_CARD_ICON_SIZE} aria-hidden="true" focusable="false" />
              </button>
            );
          })}
        </div>
        {step ? <StepResources step={step} /> : <p className="nhsn-link__help-muted">{t(HELP_TEXT.stepsEmpty)}</p>}
      </section>

      <section className="nhsn-link__help-section nhsn-link__help-section--flush">
        <h3 className="nhsn-link__help-heading">{t(HELP_TEXT.faqsTitle)}</h3>
        <Accordion
          items={FAQ_IDS.map(id => ({
            title: t(HELP_TEXT.faqQuestion(id)),
            content: <p className="nhsn-link__help-text">{t(HELP_TEXT.faqAnswer(id))}</p>
          }))}
        />
      </section>

      <section className="nhsn-link__help-section nhsn-link__help-section--flush">
        <h3 className="nhsn-link__help-heading">{t(HELP_TEXT.glossaryTitle)}</h3>
        <dl className="nhsn-link__help-glossary">
          {GLOSSARY_TERMS.map(id => (
            <div key={id}>
              <dt>{t(HELP_TEXT.glossaryTerm(id))}</dt>
              <dd>{t(HELP_TEXT.glossaryDefinition(id))}</dd>
            </div>
          ))}
        </dl>
      </section>

      <section className="nhsn-link__help-card">
        <p className="nhsn-link__help-card-title">{t(HELP_TEXT.stillNeedHelpTitle)}</p>
        <p className="nhsn-link__help-muted">{t(HELP_TEXT.stillNeedHelpText)}</p>
        <div>
          <Button
            label={t(HELP_TEXT.stillNeedHelpButton)}
            variant={NEW_BUTTON_VARIANT.SECONDARY}
            size={NEW_BUTTON_SIZE.SM}
            iconRight={null}
            onClick={onCreateTicket}
          />
        </div>
      </section>
    </div>
  );
}
