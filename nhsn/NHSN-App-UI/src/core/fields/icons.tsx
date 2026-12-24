import type {ReactNode} from 'react';

/** The line icons are drawn on the prototype's 24px grid. */
const LINE_ICON_VIEW_BOX = '0 0 24 24';

/** The expert role glyphs are drawn on the prototype's 16px grid. */
const ROLE_ICON_VIEW_BOX = '0 0 16 16';

interface IconShape {
  viewBox: string;
  body: ReactNode;
}

/** A 24px line icon from the prototype's `IC` set: one path stroked in `currentColor`. */
function line(d: string): IconShape {
  return {viewBox: LINE_ICON_VIEW_BOX, body: <path className="nhsn-link__ds-icon-stroke" d={d} />};
}

/** The design's icons, from the Blend V3.2 prototype. They paint in `currentColor`. */
export const icons = {
  arrowRight: line('M5 12h14M13 6l6 6-6 6'),
  close: line('M18 6 6 18M6 6l12 12'),
  help: line('M12 2a10 10 0 1 0 0 20a10 10 0 1 0 0-20zM9.1 9a3 3 0 0 1 5.8 1c0 2-3 3-3 3M12 17h.01'),
  alert: line('M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0zM12 9v4M12 17h.01'),
  arrowLeft: line('M19 12H5M11 18l-6-6 6-6'),
  database: line('M12 3c4.4 0 8 1.3 8 3s-3.6 3-8 3-8-1.3-8-3 3.6-3 8-3zM4 6v6c0 1.7 3.6 3 8 3s8-1.3 8-3V6M4 12v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6'),
  building: line('M4 21V5a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v16M16 9h2a2 2 0 0 1 2 2v10M2 21h20M8 7h4M8 11h4M8 15h4'),
  check: line('M20 6 9 17l-5-5'),
  circle: line('M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18z'),
  chevronRight: line('M9 6l6 6-6 6'),
  clock: line('M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18zM12 7v5l3 2'),
  download: line('M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4M7 10l5 5 5-5M12 15V3'),
  edit: line('M12 20h9M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4z'),
  file: line('M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7zM14 2v5h6M8 13h8M8 17h8'),
  flag: line('M4 22V4M4 4h13l-2 4 2 4H4'),
  info: line('M12 2a10 10 0 1 0 0 20a10 10 0 1 0 0-20zM12 16v-4M12 8h.01'),
  list: line('M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01'),
  loader: line('M21 12a9 9 0 1 1-6.2-8.6'),
  lock: line('M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zM7 11V7a5 5 0 0 1 10 0v4'),
  minus: line('M5 12h14'),
  panel: line('M3 4h18v16H3zM9 4v16'),
  plus: line('M5 12h14M12 5v14'),
  refresh: line('M3 12a9 9 0 0 1 15-6.7L21 8M21 3v5h-5M21 12a9 9 0 0 1-15 6.7L3 16M8 16H3v5'),
  search: line('M11 4a7 7 0 1 0 0 14a7 7 0 1 0 0-14zM21 21l-4.3-4.3'),
  upload: line('M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4M17 8l-5-5-5 5M12 3v12'),
  user: line('M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2M12 3a4 4 0 1 0 0 8a4 4 0 1 0 0-8z'),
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
  // The expert glyphs are the onboarding prototype's 16px role set (`ROLE_IC`: tag2, server2, beaker2).
  expertMapping: {
    viewBox: ROLE_ICON_VIEW_BOX,
    body: (
      <>
        <circle cx="4.2" cy="4.2" r="2.9" fill="none" stroke="currentColor" strokeWidth="1.2" />
        <path d="m6.3 6.3 3 3" stroke="currentColor" strokeWidth="1.2" />
        <circle cx="11.8" cy="11.8" r="3.6" fill="currentColor" />
      </>
    )
  },
  expertItEhr: {
    viewBox: ROLE_ICON_VIEW_BOX,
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
    viewBox: ROLE_ICON_VIEW_BOX,
    body: (
      <>
        <g fill="none" stroke="currentColor" strokeWidth="1.1">
          <path d="M2.5 2.5h11M2.5 2.5v11M2.5 9 7 7l1.5-4.5M7 7l4 2 2.5-6.5M2.5 13.5 6 11" />
          <g fill="var(--nhsn-surface)">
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
  // Added from the onboarding prototype (Lantana_onboarding 4.html), which uses them as well.
  eye: line('M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12zM12 9a3 3 0 1 0 0 6a3 3 0 1 0 0-6z'),
  mapPin: line('M12 21s-7-6.2-7-12a7 7 0 0 1 14 0c0 5.8-7 12-7 12zM12 6.5a2.5 2.5 0 1 0 0 5a2.5 2.5 0 1 0 0-5z'),
  trash: line('M3 6h18M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2'),
  users: line('M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2M9 3a4 4 0 1 0 0 8a4 4 0 1 0 0-8zM23 21v-2a4 4 0 0 0-3-3.9M16 3.1a4 4 0 0 1 0 7.8')
} satisfies Record<string, IconShape>;

export type IconName = keyof typeof icons;
