import type {ButtonSize, ButtonVariant} from './Button';
import type {DialogPlacement} from './Dialog';
import type {IconName} from './icons';
import type {SupportKind} from './SupportIcon';
import {BUTTON_SIZE, BUTTON_VARIANT, DIALOG_PLACEMENT} from '../shared/appConstants';

export const BUTTON_VARIANT_CLASS: Record<ButtonVariant, string> = {
  [BUTTON_VARIANT.PRIMARY]: 'nhsn-link__ds-button--primary',
  [BUTTON_VARIANT.TERTIARY]: 'nhsn-link__ds-button--tertiary',
  [BUTTON_VARIANT.OUTLINE]: 'nhsn-link__ds-button--outline',
  [BUTTON_VARIANT.SUBTLE]: 'nhsn-link__ds-button--subtle',
  [BUTTON_VARIANT.DANGER]: 'nhsn-link__ds-button--danger'
};

export const BUTTON_SIZE_CLASS: Record<ButtonSize, string> = {
  [BUTTON_SIZE.MD]: '',
  [BUTTON_SIZE.SM]: ' nhsn-link__ds-button--sm',
  [BUTTON_SIZE.LG]: ' nhsn-link__ds-button--lg'
};

export const ICON_NAME = {
  ARROW_RIGHT: 'arrowRight',
  CLOSE: 'close',
  HELP: 'help',
  OPEN_DRAWER: 'openDrawer'
} as const satisfies Record<string, IconName>;

/** Each recommended-expert kind's glyph in `icons.tsx`. */
export const SUPPORT_ICON_NAME: Record<SupportKind, IconName> = {
  mapping: 'expertMapping',
  it: 'expertItEhr',
  clinical: 'expertQuality'
};

export const BUTTON_ICON_SIZE = 18;

export const LINK_ICON_SIZE = 16;

export const DIALOG_PLACEMENT_CLASS: Record<DialogPlacement, string> = {
  [DIALOG_PLACEMENT.CENTER]: '',
  [DIALOG_PLACEMENT.SIDE]: ' nhsn-link__ds-dialog-panel--side'
};

/** What Tab can land on inside a dialog, for keeping focus there. */
export const DIALOG_FOCUSABLE =
  'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), summary, [tabindex]:not([tabindex="-1"])';
