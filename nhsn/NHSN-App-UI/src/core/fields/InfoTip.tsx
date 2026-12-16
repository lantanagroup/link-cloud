import {LuInfo} from 'react-icons/lu';

export interface InfoTipProps {
  /** Already translated. The button's accessible name and the tooltip shown on hover and keyboard focus. */
  text: string;
  className?: string;
}

/** The design's ⓘ beside a section label; same markup and classes as TextField's `info`. */
export function InfoTip({text, className}: InfoTipProps) {
  return (
    <span className={className ? `nhsn-link__ds-info ${className}` : 'nhsn-link__ds-info'}>
      <button type="button" className="nhsn-link__ds-info-trigger" aria-label={text}>
        <LuInfo size={14} aria-hidden="true" focusable="false" />
      </button>
      <span className="nhsn-link__ds-info-tip" aria-hidden="true">
        {text}
      </span>
    </span>
  );
}
