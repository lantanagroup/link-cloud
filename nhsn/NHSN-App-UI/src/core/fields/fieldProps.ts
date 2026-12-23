import type {ButtonProps as KendoButtonProps} from '@progress/kendo-react-buttons';

/**
 * Kendo adds a theme class only for a mode that is set; `null` leaves just the
 * base `k-button`, so the design classes set the look. Kendo's types omit
 * `null` though its class builder skips any falsy mode, hence the one cast.
 */
export const NO_KENDO_THEME = {size: null, rounded: null, fillMode: null, themeColor: null} as unknown as Pick<
  KendoButtonProps,
  'size' | 'rounded' | 'fillMode' | 'themeColor'
>;

/** Joins the ids of whichever description elements are on screen into `aria-describedby`. */
export function describedBy(...ids: Array<string | false | undefined>): string | undefined {
  const present = ids.filter(Boolean);
  return present.length > 0 ? present.join(' ') : undefined;
}
