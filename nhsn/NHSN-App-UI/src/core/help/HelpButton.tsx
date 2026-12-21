import {useTranslation} from 'react-i18next';
import {LuCircleHelp} from 'react-icons/lu';
import {Button} from '../fields';
import {ARIA_HAS_POPUP, BUTTON_SIZE, BUTTON_VARIANT, I18N_NS_ONBOARDING} from '../shared/appConstants';
import {HELP_TEXT} from './constants';
import {useHelp} from './HelpContext';

/** The Help entry point a screen places in its title row: a text button that opens the panel at the FAQs. */
export function HelpButton() {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  const {open} = useHelp();
  return (
    <Button
      kind="text"
      label={t(HELP_TEXT.label)}
      ariaHasPopup={ARIA_HAS_POPUP.DIALOG}
      variant={BUTTON_VARIANT.TERTIARY}
      size={BUTTON_SIZE.SM}
      iconLeft={LuCircleHelp}
      iconRight={null}
      onClick={() => open()}
    />
  );
}
