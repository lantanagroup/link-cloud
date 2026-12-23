import {useTranslation} from 'react-i18next';
import {I18N_NS_ONBOARDING} from '../shared/appConstants';
import {HELP_TEXT} from './constants';
import {ExpertList} from './ExpertList';

/** The Your experts tab: who the support icons on each task stand for, and what each person helps with. */
export function ExpertsView() {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  return (
    <section className="nhsn-link__help-section">
      <h3 className="nhsn-link__help-heading">{t(HELP_TEXT.expertsTitle)}</h3>
      <p className="nhsn-link__help-text">{t(HELP_TEXT.expertsIntro)}</p>
      <ExpertList />
      <p className="nhsn-link__help-text">{t(HELP_TEXT.expertsOutro)}</p>
    </section>
  );
}
