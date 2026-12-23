import type {ReactNode} from 'react';
import type {IconType} from 'react-icons';

/** The expert glyphs are drawn on the prototype's 16px grid. */
const EXPERT_ICON_VIEW_BOX = '0 0 16 16';

/** Set on an ancestor to colour an icon's filled part; the half circle's right half, for one. Black when unset. */
const ICON_FILL_VAR = '--nhsn-link-icon-fill';
const ICON_FILL_DEFAULT = '#000';

interface IconShape {
  viewBox: string;
  body: ReactNode;
}

/** The welcome screen's icons, from the Blend V3.2 prototype. They paint in `currentColor`. */
export const icons = {
  arrowRight: {
    viewBox: '0 0 24 24',
    body: <path className="nhsn-link__ds-icon-stroke" d="M5 12h14M13 6l6 6-6 6" />
  },
  close: {
    viewBox: '0 0 24 24',
    body: <path className="nhsn-link__ds-icon-stroke" d="M18 6 6 18M6 6l12 12" />
  },
  help: {
    viewBox: '0 0 24 24',
    body: (
      <path
        className="nhsn-link__ds-icon-stroke"
        d="M12 2a10 10 0 1 0 0 20a10 10 0 1 0 0-20zM9.1 9a3 3 0 0 1 5.8 1c0 2-3 3-3 3M12 17h.01"
      />
    )
  },
  openDrawer: {
    viewBox: '0 0 22 18',
    body: (
      <>
        <rect x="1" y="1" width="20" height="16" rx="1" fill="none" stroke="currentColor" strokeWidth="1.6" />
        <path d="M1 1h6.5v16H1z" fill="currentColor" />
        <path d="M9.5 9h8M14.5 5.8 17.7 9l-3.2 3.2" fill="none" stroke="currentColor" strokeWidth="1.6" />
      </>
    )
  },
  expertMapping: {
    viewBox: EXPERT_ICON_VIEW_BOX,
    body: (
      <>
        <circle cx="4.2" cy="4.2" r="2.9" fill="none" stroke="currentColor" strokeWidth="1.2" />
        <path d="m6.3 6.3 3 3" stroke="currentColor" strokeWidth="1.2" />
        <circle cx="11.8" cy="11.8" r="3.6" fill="currentColor" />
      </>
    )
  },
  expertItEhr: {
    viewBox: EXPERT_ICON_VIEW_BOX,
    body: (
      <>
        <path
          d="M8 .8v4.4M6.2 3.6 8 5.4l1.8-1.8M8 15.2v-4.4M6.2 12.4 8 10.6l1.8 1.8M.8 8h4.4M3.6 6.2 5.4 8 3.6 9.8M15.2 8h-4.4M12.4 6.2 10.6 8l1.8 1.8"
          fill="none"
          stroke="currentColor"
          strokeWidth="1.2"
        />
        <circle cx="8" cy="8" r="1" fill="currentColor" />
      </>
    )
  },
  expertQuality: {
    viewBox: EXPERT_ICON_VIEW_BOX,
    body: (
      <>
        <g fill="none" stroke="currentColor" strokeWidth="1.1">
          <path d="M2.5 2.5h11M2.5 2.5v11M2.5 9 7 7l1.5-4.5M7 7l4 2 2.5-6.5M2.5 13.5 6 11" />
          <g className="nhsn-link__ds-icon-hollow">
            <circle cx="2.5" cy="2.5" r="1.5" />
            <circle cx="8.5" cy="2.5" r="1.5" />
            <circle cx="2.5" cy="9" r="1.5" />
          </g>
        </g>
        <g fill="currentColor">
          <circle cx="13.5" cy="2.5" r="1.7" />
          <circle cx="11" cy="9" r="1.7" />
          <circle cx="2.5" cy="13.5" r="1.7" />
          <circle cx="6.5" cy="11" r="1.4" />
        </g>
      </>
    )
  },
  halfCircle: {
    viewBox: '0 0 16 16',
    body: (
      <>
        <circle cx="8" cy="8" r="7" fill="none" stroke="currentColor" strokeWidth="2" />
        <path d="M8 2a6 6 0 0 1 0 12z" fill={`var(${ICON_FILL_VAR}, ${ICON_FILL_DEFAULT})`} />
      </>
    )
  }
} satisfies Record<string, IconShape>;

export type IconName = keyof typeof icons;

/** The half circle as a Badge `icon`. Colour it with `--nhsn-link-icon-fill` on an ancestor. */
export const HalfCircleIcon: IconType = () => (
  <svg viewBox={icons.halfCircle.viewBox} width="1em" height="1em" focusable="false" aria-hidden="true">
    {icons.halfCircle.body}
  </svg>
);
