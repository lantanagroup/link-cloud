/**
 * Builds the props object the nhsn-react-core field renderers expect.
 *
 * Those renderers are typed as `(fieldRenderProps: FieldRenderProps) => JSX`,
 * which reads like they must live inside a Kendo `<Form>`. They do not: each is
 * a plain component of its props with no form-context lookup, so the shared
 * fields drive them straight from their own controlled props.
 *
 * `FormDropDownList` calls `onBlur()` unguarded, so one is always supplied.
 */

import type {ButtonProps as KendoButtonProps} from '@progress/kendo-react-buttons';
import type {FieldRenderProps} from '@progress/kendo-react-form';
import {REQUIRED} from '@nhsn/nhsn-react-core';

export interface RenderPropsInput<T> {
  id: string;
  label: string;
  value: T;
  error?: string;
  hint?: string;
  required?: boolean;
  disabled?: boolean;
  onBlur?: () => void;
}

/**
 * The renderers are typed as taking Kendo's full `FieldRenderProps`, but at
 * runtime each destructures only the properties below and spreads the rest onto
 * its Kendo control. The assertion is made once, here, rather than per field.
 */
export function toRenderProps<T>(props: RenderPropsInput<T>, extra: Record<string, unknown> = {}): FieldRenderProps {
  const renderProps = {
    id: props.id,
    name: props.id,
    label: props.label,
    value: props.value,
    disabled: props.disabled,
    required: props.required ? REQUIRED.YES : REQUIRED.NO,
    hint: props.hint,
    // The package renders validationMessage only when touched is true, so an error we were asked to show sets both.
    touched: Boolean(props.error),
    visited: Boolean(props.error),
    modified: false,
    valid: !props.error,
    validationMessage: props.error,
    onBlur: props.onBlur ?? noop,
    onFocus: noop,
    onChange: noop,
    ...extra
  };

  return renderProps as unknown as FieldRenderProps;
}

/** Kendo change events carry the new value on `event.value`. */
export function valueOf<T>(event: unknown): T {
  return (event as {value: T})?.value;
}

function noop() {
  // FormDropDownList calls onBlur() without a guard.
}

/** Joins the ids of whichever description elements are on screen into `aria-describedby`. */
export function describedBy(...ids: Array<string | false | undefined>): string | undefined {
  const present = ids.filter(Boolean);
  return present.length > 0 ? present.join(' ') : undefined;
}

/**
 * Kendo adds a theme class only for a mode that is set; `null` leaves just the
 * base `k-button`, so the design classes set the look. Kendo's types omit
 * `null` though its class builder skips any falsy mode, hence the one cast.
 */
export const NO_KENDO_THEME = {size: null, rounded: null, fillMode: null, themeColor: null} as unknown as Pick<
  KendoButtonProps,
  'size' | 'rounded' | 'fillMode' | 'themeColor'
>;
