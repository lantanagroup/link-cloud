export type SupportKind = 'it' | 'mapping' | 'clinical';

export interface SupportIconProps {
  kind: SupportKind;
  size: number;
  /** Already translated. Gives the icon an accessible name; omit when text beside it already says it. */
  label?: string;
}

/** The three recommended-expert glyphs, redrawn from `icons/support-*.svg` with `currentColor`. */
export function SupportIcon({kind, size, label}: SupportIconProps) {
  return (
    <svg
      className="nhsn-link__ds-support-icon"
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={2}
      strokeLinecap="round"
      strokeLinejoin="round"
      role={label ? 'img' : undefined}
      aria-label={label}
      aria-hidden={label ? undefined : true}
      focusable="false">
      {kind === 'it' && (
        <>
          <path d="M12 2v7M9.5 6.5L12 9l2.5-2.5" />
          <path d="M12 22v-7M9.5 17.5L12 15l2.5 2.5" />
          <path d="M2 12h7M6.5 9.5L9 12l-2.5 2.5" />
          <path d="M22 12h-7M17.5 9.5L15 12l2.5 2.5" />
          <g fill="currentColor" stroke="none">
            <circle cx="5" cy="5" r="1.4" />
            <circle cx="19" cy="5" r="1.4" />
            <circle cx="5" cy="19" r="1.4" />
            <circle cx="19" cy="19" r="1.4" />
          </g>
        </>
      )}
      {kind === 'mapping' && (
        <>
          <circle cx="6.5" cy="6.5" r="3.5" />
          <path d="M9 9l5.2 5.2" />
          <circle cx="17" cy="17" r="4" fill="currentColor" />
        </>
      )}
      {kind === 'clinical' && (
        <>
          <circle cx="5" cy="5" r="2.2" />
          <circle cx="19" cy="5" r="2.2" />
          <circle cx="5" cy="19" r="2.2" fill="currentColor" />
          <circle cx="17" cy="17" r="2.2" fill="currentColor" />
          <path d="M7.2 5h9.6" />
          <path d="M5 7.2v9.6" />
          <path d="M6.6 6.6l8.8 8.8" />
          <path d="M19 7.2v3.3" />
        </>
      )}
    </svg>
  );
}
