import {useTranslation} from 'react-i18next';
import {Icon} from '../fields';
import {EXPERT_ICON, EXPERTS, I18N_NS_ONBOARDING} from '../shared/appConstants';
import {HELP_EXPERT_ICON_SIZE, HELP_TEXT} from './constants';

/** The Your experts tab: who the support icons on each task stand for, and what each person helps with. */
export function ExpertsView() {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  return (
    <section className="nhsn-link__help-section">
      <h3 className="nhsn-link__help-heading">{t(HELP_TEXT.expertsTitle)}</h3>
      <p className="nhsn-link__help-text">{t(HELP_TEXT.expertsIntro)}</p>
      <ul className="nhsn-link__help-guidance">
        {EXPERTS.map(kind => (
          <li key={kind}>
            <Icon name={EXPERT_ICON[kind]} size={HELP_EXPERT_ICON_SIZE} />
            <span>
              <strong>{t(HELP_TEXT.expertName(kind))}</strong>: {t(HELP_TEXT.expertRole(kind))}
            </span>
          </li>
        ))}
      </ul>
      <p className="nhsn-link__help-text">{t(HELP_TEXT.expertsOutro)}</p>
    </section>
  );
}
