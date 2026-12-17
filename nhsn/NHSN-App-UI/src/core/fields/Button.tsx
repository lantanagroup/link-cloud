import {useId} from 'react';
import type {MouseEvent} from 'react';
import {Button as KendoButton} from '@progress/kendo-react-buttons';
import type {IconType} from 'react-icons';
import {LuArrowUpRight, LuCheck, LuLoaderCircle, LuTriangleAlert, LuX} from 'react-icons/lu';
import {Icon} from './Icon';
import type {IconName} from './icons';
import {NO_KENDO_THEME} from './fieldProps';
import {BUTTON_ICON_SIZE, BUTTON_SIZE_CLASS, BUTTON_VARIANT_CLASS, ICON_NAME} from './fieldConstants';
import type {StatusIconStatus} from './taskStatus';
import {ARIA_HAS_POPUP, BUTTON_SIZE, BUTTON_VARIANT, ICON_BUTTON_VARIANT_CLASS, STATUS_ICON_CLASS} from '../shared/appConstants';
import '../nhsn-tokens.css';

export type ButtonVariant = (typeof BUTTON_VARIANT)[keyof typeof BUTTON_VARIANT];
export type ButtonSize = (typeof BUTTON_SIZE)[keyof typeof BUTTON_SIZE];
export type IconButtonVariant = 'outline' | 'ghost' | 'danger';
export type IconButtonSize = 'md' | 'lg';

/** One of the design's own icons (`icons.tsx`), or a react-icons component. */
export type ButtonIcon = IconName | IconType;

/** The design's NhsnButton: a labelled action, on the Kendo Button. */
export interface TextButtonProps {
  kind?: 'text';
  /** Already translated. */
  label: string;
  variant?: ButtonVariant;
  size?: ButtonSize;
  iconLeft?: ButtonIcon;
  /** Defaults to an arrow; pass `null` for none. */
  iconRight?: ButtonIcon | null;
  /** Set when the button opens the Help drawer. */
  ariaHasPopup?: typeof ARIA_HAS_POPUP.DIALOG;
  disabled?: boolean;
  /** Swaps the left icon for a spinner and the label for `loadingLabel`, and blocks clicks while keeping focus. */
  loading?: boolean;
  /** Already translated. Falls back to `label`. */
  loadingLabel?: string;
  /** Shown under the button only while it is disabled or loading. */
  hint?: string;
  hintAlign?: 'start' | 'center';
  fullWidth?: boolean;
  minWidth?: string | number;
  /** Already translated. For a repeated button whose label does not say which item it acts on. */
  ariaLabel?: string;
  onClick?: (event: MouseEvent<HTMLButtonElement>) => void;
}

/** The design's NhsnIconButton: an icon-only action, for table rows. */
export interface IconOnlyButtonProps {
  kind: 'icon';
  icon?: ButtonIcon;
  /** Already translated. The accessible name, so it must say which row it acts on. */
  label: string;
  variant?: IconButtonVariant;
  size?: IconButtonSize;
  disabled?: boolean;
  /** Already translated. Shown as the tooltip while disabled. */
  disabledReason?: string;
  onClick?: (event: MouseEvent<HTMLButtonElement>) => void;
}

/** The design's NhsnStatusIcon: a task status ring. Not interactive, so it renders no `<button>` and takes no `onClick`. */
export interface StatusButtonProps {
  kind: 'status';
  status: StatusIconStatus;
  /** 16 legend, 22 inline, 26 dashboard task. */
  size?: number;
  /** Shows `label` beside the ring. When false the ring itself carries `label` as its accessible name. */
  showLabel?: boolean;
  /** Already translated status text. */
  label: string;
}

export type ButtonProps = TextButtonProps | IconOnlyButtonProps | StatusButtonProps;

export function Button(props: ButtonProps) {
  if (props.kind === 'icon') {
    return <IconOnlyButton {...props} />;
  }
  if (props.kind === 'status') {
    return <StatusRing {...props} />;
  }
  return <TextButton {...props} />;
}

/** A decorative icon: the design's own by name, or a react-icons component. */
function ButtonGlyph({icon, size}: {icon: ButtonIcon; size: number}) {
  if (typeof icon === 'string') {
    return <Icon name={icon} size={size} />;
  }
  const Glyph = icon;
  return <Glyph size={size} aria-hidden="true" focusable="false" />;
}

function TextButton({
  label,
  variant = BUTTON_VARIANT.PRIMARY,
  size = BUTTON_SIZE.MD,
  iconLeft,
  iconRight = ICON_NAME.ARROW_RIGHT,
  ariaHasPopup,
  disabled = false,
  loading = false,
  loadingLabel,
  hint,
  hintAlign = 'start',
  fullWidth = false,
  minWidth,
  ariaLabel,
  onClick
}: TextButtonProps) {
  const hintId = useId();
  const blocked = disabled || loading;
  const showHint = blocked && Boolean(hint);

  const button = (
    <KendoButton
      type="button"
      {...NO_KENDO_THEME}
      className={`nhsn-link__ds-button ${BUTTON_VARIANT_CLASS[variant]}${BUTTON_SIZE_CLASS[size]}${fullWidth ? ' nhsn-link__ds-button--full' : ''}${blocked ? ' nhsn-link__ds-button--blocked' : ''}${loading ? ' nhsn-link__ds-button--loading' : ''}`}
      style={minWidth === undefined ? undefined : {minWidth}}
      disabled={disabled}
      aria-haspopup={ariaHasPopup}
      aria-disabled={loading || undefined}
      aria-busy={loading || undefined}
      aria-label={ariaLabel}
      aria-describedby={showHint ? hintId : undefined}
      onClick={event => {
        if (!blocked) {
          onClick?.(event);
        }
      }}>
      {loading && (
        <LuLoaderCircle size={BUTTON_ICON_SIZE} className="nhsn-link__ds-spin" aria-hidden="true" focusable="false" />
      )}
      {iconLeft && !loading && <ButtonGlyph icon={iconLeft} size={BUTTON_ICON_SIZE} />}
      <span>{loading ? (loadingLabel ?? label) : label}</span>
      {iconRight && <ButtonGlyph icon={iconRight} size={BUTTON_ICON_SIZE} />}
    </KendoButton>
  );

  // The wrapper is only there to lay out a hint or a full-width button.
  if (!hint && !fullWidth) {
    return button;
  }

  return (
    <div
      className={`nhsn-link__ds-button-wrap${fullWidth ? ' nhsn-link__ds-button-wrap--full' : ''}${hintAlign === 'center' ? ' nhsn-link__ds-button-wrap--center' : ''}`}>
      {button}
      {showHint && (
        <span id={hintId} className="nhsn-link__ds-button-hint">
          {hint}
        </span>
      )}
    </div>
  );
}

function IconOnlyButton({
  icon = LuArrowUpRight,
  label,
  variant = BUTTON_VARIANT.OUTLINE,
  size = BUTTON_SIZE.MD,
  disabled = false,
  disabledReason,
  onClick
}: IconOnlyButtonProps) {
  return (
    <KendoButton
      type="button"
      {...NO_KENDO_THEME}
      className={`nhsn-link__ds-icon-button ${ICON_BUTTON_VARIANT_CLASS[variant]} ${size === BUTTON_SIZE.LG ? 'nhsn-link__ds-icon-button--lg' : 'nhsn-link__ds-icon-button--md'}`}
      aria-label={label}
      title={disabled ? disabledReason || label : label}
      disabled={disabled}
      onClick={onClick}>
      <ButtonGlyph icon={icon} size={size === BUTTON_SIZE.LG ? 20 : 18} />
    </KendoButton>
  );
}

function StatusRing({status, size = 22, showLabel = true, label}: StatusButtonProps) {
  const glyphSize = Math.round(size * 0.64);
  const dotSize = Math.max(2, Math.round(size / 7));
  const ringStyle = {width: size, height: size, borderWidth: size >= 24 ? 2 : 1.5};

  return (
    <span className="nhsn-link__ds-status-wrap">
      <span
        className={`nhsn-link__ds-status ${STATUS_ICON_CLASS[status]}`}
        style={ringStyle}
        role={showLabel ? undefined : 'img'}
        aria-label={showLabel ? undefined : label}
        aria-hidden={showLabel ? true : undefined}>
        {status === 'progress' && (
          <span className="nhsn-link__ds-status-dots">
            {[0, 1, 2].map(dot => (
              <span key={dot} className="nhsn-link__ds-status-dot" style={{width: dotSize, height: dotSize}} />
            ))}
          </span>
        )}
        {(status === 'complete' || status === 'success') && (
          <LuCheck size={glyphSize} aria-hidden="true" focusable="false" />
        )}
        {status === 'failed' && <LuX size={glyphSize} aria-hidden="true" focusable="false" />}
        {status === 'attention' && <LuTriangleAlert size={size} aria-hidden="true" focusable="false" />}
        {status === 'loading' && (
          <LuLoaderCircle size={glyphSize} className="nhsn-link__ds-spin" aria-hidden="true" focusable="false" />
        )}
      </span>
      {showLabel && (
        <span className={`nhsn-link__ds-status-label${size <= 16 ? ' nhsn-link__ds-status-label--sm' : ''}`}>
          {label}
        </span>
      )}
    </span>
  );
}
