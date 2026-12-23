import {useTranslation} from 'react-i18next';
import {Button} from '../fields';
import {ARIA_HAS_POPUP, NEW_BUTTON_SIZE, NEW_BUTTON_VARIANT, I18N_NS_ONBOARDING} from '../shared/appConstants';
import {HELP_TEXT} from './constants';
import {useHelp} from './HelpContext';

/** The Help entry point a screen places in its title row: a text button that opens the panel at the FAQs. */
export function HelpButton() {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  const {open} = useHelp();
  return (
    <Button
      label={t(HELP_TEXT.label)}
      ariaHasPopup={ARIA_HAS_POPUP.DIALOG}
      variant={NEW_BUTTON_VARIANT.TERTIARY}
      size={NEW_BUTTON_SIZE.SM}
      iconLeft="help"
      iconRight={null}
      onClick={() => open()}
    />
  );
}
