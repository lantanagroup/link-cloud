import {useId} from 'react';
import type {ReactNode} from 'react';
import {Icon} from './Icon';
import type {IconName} from './icons';
import {BAND_ICON_SIZE} from '../shared/appConstants';

export interface BandProps {
  icon: IconName;
  /** Already translated. */
  title: string;
  /** Already translated. */
  description: string;
  /** Placed after the description, for example a "Learn more" Link. */
  learnMore?: ReactNode;
  /** The band's buttons, for example Download, Instructions and Upload completed worksheets. */
  actions: ReactNode;
}

/** The design's horizontal band: an icon tile, a short text and its actions in one row. */
export function Band({icon, title, description, learnMore, actions}: BandProps) {
  const headingId = useId();

  return (
    <section className="nhsn-link__ds-band" aria-labelledby={headingId}>
      <span className="nhsn-link__ds-band-icon">
        <Icon name={icon} size={BAND_ICON_SIZE} />
      </span>
      <div className="nhsn-link__ds-band-text">
        <h2 id={headingId} className="nhsn-link__ds-band-title">
          {title}
        </h2>
        <p className="nhsn-link__ds-band-description">
          {description}
          {learnMore}
        </p>
      </div>
      <div className="nhsn-link__ds-band-actions">{actions}</div>
    </section>
  );
}
