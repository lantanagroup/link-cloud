import type {ReactNode} from 'react';
import {Button as KendoButton} from '@progress/kendo-react-buttons';
import './Button.css';
import {Icon} from './Icon';
import type {IconName} from './icons';
import {NO_KENDO_THEME} from './fieldProps';
import type {ARIA_HAS_POPUP, ButtonSize, ButtonVariant} from '../shared/appConstants';
import {
  BUTTON_KIND,
  BUTTON_SIZE,
  BUTTON_VARIANT,
  BUTTON_ICON_SIZE,
  BUTTON_SIZE_CLASS,
  BUTTON_VARIANT_CLASS,
  ICON_NAME
} from '../shared/appConstants';

interface ButtonBase {
  /** Already translated. The visible text, or the accessible name of an icon button. */
  label: string;
  disabled?: boolean;
  /** Set when the button shows and hides something. */
  ariaExpanded?: boolean;
  ariaDescribedBy?: string;
  /** Set when the button opens a dialog. */
  ariaHasPopup?: (typeof ARIA_HAS_POPUP)[keyof typeof ARIA_HAS_POPUP];
  onClick: () => void;
}

/** The design's NhsnButton: a labelled action. */
interface TextButton extends ButtonBase {
  kind?: typeof BUTTON_KIND.TEXT;
  variant?: ButtonVariant;
  size?: ButtonSize;
  iconLeft?: IconName;
  /** Defaults to an arrow; pass `null` for none. */
  iconRight?: IconName | null;
  ariaLabel?: string;
}

/** The design's NhsnIconButton: an icon alone, named by `label`. The component it sits in places and colours it. */
interface IconButton extends ButtonBase {
  kind: typeof BUTTON_KIND.ICON;
  icon: IconName;
  iconSize?: number;
}

/**
 * A task in StepCard or TaskRail. A locked task is announced as disabled and never runs `onClick`, but
 * stays focusable so its reason can be read; the parent sets the look through `className`.
 */
interface TaskButton extends ButtonBase {
  kind: typeof BUTTON_KIND.TASK;
  className: string;
  /** Locked. */
  unavailable: boolean;
  /** Runs instead of `onClick` while locked, for example to say what the task needs first. */
  onUnavailableClick?: () => void;
  /** Already translated. Replaces the visible text as the name, which it must begin with, for example "Map Location Codes, In Progress". */
  ariaLabel?: string;
  /** Marks the task the page is showing. */
  current?: boolean;
  /** Replaces `label` as the content; `label` stays the fallback text. */
  children?: ReactNode;
}

export type ButtonProps = TextButton | IconButton | TaskButton;

export interface ButtonContentProps {
  label: string;
  iconLeft?: IconName;
  iconRight?: IconName | null;
}

export function buttonClassName(variant: ButtonVariant = BUTTON_VARIANT.PRIMARY, size: ButtonSize = BUTTON_SIZE.MD): string {
  return `nhsn-link__ds-button ${BUTTON_VARIANT_CLASS[variant]}${BUTTON_SIZE_CLASS[size]}`;
}

export function ButtonContent({label, iconLeft, iconRight = ICON_NAME.ARROW_RIGHT}: ButtonContentProps) {
  return (
    <>
      {iconLeft && <Icon name={iconLeft} size={BUTTON_ICON_SIZE} />}
      <span>{label}</span>
      {iconRight && <Icon name={iconRight} size={BUTTON_ICON_SIZE} />}
    </>
  );
}

/** Every kind sits on the Kendo Button with its theme turned off, so the design classes set the look. */
export function Button(props: ButtonProps) {
  const {label, disabled = false, ariaExpanded, ariaDescribedBy, ariaHasPopup, onClick} = props;
  const shared = {
    type: 'button' as const,
    ...NO_KENDO_THEME,
    disabled,
    'aria-expanded': ariaExpanded,
    'aria-describedby': ariaDescribedBy,
    'aria-haspopup': ariaHasPopup,
    onClick
  };

  if (props.kind === BUTTON_KIND.ICON) {
    return (
      <KendoButton {...shared} className="nhsn-link__ds-icon-button" aria-label={label}>
        <Icon name={props.icon} size={props.iconSize ?? BUTTON_ICON_SIZE} />
      </KendoButton>
    );
  }

  if (props.kind === BUTTON_KIND.TASK) {
    return (
      <KendoButton
        {...shared}
        className={props.className}
        aria-label={props.ariaLabel}
        aria-current={props.current ? 'page' : undefined}
        aria-disabled={props.unavailable || undefined}
        onClick={() => (props.unavailable ? props.onUnavailableClick?.() : onClick())}>
        {props.children ?? label}
      </KendoButton>
    );
  }

  return (
    <KendoButton {...shared} className={buttonClassName(props.variant, props.size)} aria-label={props.ariaLabel}>
      <ButtonContent label={label} iconLeft={props.iconLeft} iconRight={props.iconRight} />
    </KendoButton>
  );
}
