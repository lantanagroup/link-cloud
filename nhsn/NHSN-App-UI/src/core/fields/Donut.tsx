import type {VizTone} from '../shared/appConstants';
import {DONUT_SIZE, DONUT_STROKE, VIZ_TONE_CLASS} from '../shared/appConstants';

export interface DonutSegment {
  /** Already translated; also the segment's key. */
  label: string;
  value: number;
  tone: VizTone;
}

export interface DonutProps {
  segments: DonutSegment[];
  /** Already translated. What the chart shows, for example "Measure results: 18 passed, 2 failed". */
  ariaLabel: string;
  /** The figure in the middle, for example the total. */
  centerValue?: string;
  /** Already translated, under the figure, for example "patients". */
  centerLabel?: string;
  /** Set false for the ring and centre figure alone; the default draws the legend. */
  showLegend?: boolean;
}

interface Arc extends DonutSegment {
  length: number;
  offset: number;
}

/** Each segment's arc length and start on a circle of the given circumference. */
export function donutArcs(segments: DonutSegment[], circumference: number): Arc[] {
  const total = segments.reduce((sum, segment) => sum + segment.value, 0);
  let start = 0;
  return segments.map(segment => {
    const length = total > 0 ? (segment.value / total) * circumference : 0;
    const arc = {...segment, length, offset: -start};
    start += length;
    return arc;
  });
}

/** The design's donut with a figure in the middle. */
export function Donut({segments, ariaLabel, centerValue, centerLabel, showLegend = true}: DonutProps) {
  const radius = (DONUT_SIZE - DONUT_STROKE) / 2;
  const centre = DONUT_SIZE / 2;
  const circumference = 2 * Math.PI * radius;

  return (
    <figure className="nhsn-link__ds-donut">
      <div className="nhsn-link__ds-donut-chart" role="img" aria-label={ariaLabel}>
        <svg viewBox={`0 0 ${DONUT_SIZE} ${DONUT_SIZE}`} focusable="false" aria-hidden="true">
          <circle className="nhsn-link__ds-donut-track" cx={centre} cy={centre} r={radius} strokeWidth={DONUT_STROKE} />
          {donutArcs(segments, circumference).map(arc => (
            <circle
              key={arc.label}
              className={`nhsn-link__ds-donut-arc ${VIZ_TONE_CLASS[arc.tone]}`}
              cx={centre}
              cy={centre}
              r={radius}
              strokeWidth={DONUT_STROKE}
              strokeDasharray={`${arc.length} ${circumference - arc.length}`}
              strokeDashoffset={arc.offset}
              transform={`rotate(-90 ${centre} ${centre})`}
            />
          ))}
        </svg>
        {(centerValue || centerLabel) && (
          <span className="nhsn-link__ds-donut-centre" aria-hidden="true">
            {centerValue && <b>{centerValue}</b>}
            {centerLabel && <span>{centerLabel}</span>}
          </span>
        )}
      </div>
      {showLegend && (
        <figcaption>
          <ul className="nhsn-link__ds-donut-legend">
            {segments.map(segment => (
              <li key={segment.label}>
                <span className={`nhsn-link__ds-donut-dot ${VIZ_TONE_CLASS[segment.tone]}`} aria-hidden="true" />
                <span>{segment.label}</span>
                <b>{segment.value}</b>
              </li>
            ))}
          </ul>
        </figcaption>
      )}
    </figure>
  );
}
