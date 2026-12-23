import {useTranslation} from 'react-i18next';
import {Icon} from '../fields';
import {EXPERT_ICON, EXPERTS, I18N_NS_ONBOARDING} from '../shared/appConstants';
import {HELP_EXPERT_ICON_SIZE, HELP_TEXT} from './constants';

/** Each recommended expert, its glyph in a tinted circle and what it helps with: the Your experts tab and the Dashboard's Learn more dialog. */
export function ExpertList() {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  return (
    <ul className="nhsn-link__help-experts">
      {EXPERTS.map(kind => (
        <li key={kind} className="nhsn-link__help-expert">
          <span className="nhsn-link__help-expert-icon">
            <Icon name={EXPERT_ICON[kind]} size={HELP_EXPERT_ICON_SIZE} />
          </span>
          <span>
            <strong>{t(HELP_TEXT.expertName(kind))}</strong>: {t(HELP_TEXT.expertRole(kind))}
          </span>
        </li>
      ))}
    </ul>
  );
}
