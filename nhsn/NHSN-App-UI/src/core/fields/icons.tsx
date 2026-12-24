import type {ReactNode} from 'react';

/** The line icons are drawn on the prototype's 24px grid. */
const LINE_ICON_VIEW_BOX = '0 0 24 24';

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
  trash: line('M3 6h18M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2'),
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
  expertMapping: line('M20.6 13.4 13.4 20.6a2 2 0 0 1-2.8 0L3 13V3h10l7.6 7.6a2 2 0 0 1 0 2.8zM7.5 7.5h.01'),
  expertItEhr: line('M4 3h16v8H4zM4 13h16v8H4zM8 7h.01M8 17h.01'),
  expertQuality: line('M9 3h6M10 3v6L4.5 18.5A1.7 1.7 0 0 0 6 21h12a1.7 1.7 0 0 0 1.5-2.5L14 9V3M7 15h10')
} satisfies Record<string, IconShape>;

export type IconName = keyof typeof icons;
