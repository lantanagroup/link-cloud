import {Fragment} from 'react';

export interface PieSegment {
  /** Already translated. */
  label: string;
  value: number;
  /** A `--nhsn-viz-*` token, for example `var(--nhsn-viz-passed)`. */
  color: string;
}

export interface PieChartProps {
  segments: PieSegment[];
  size?: number;
  showLegend?: boolean;
  /** Already translated. Defaults to each segment's label and value, which the legend repeats visibly. */
  ariaLabel?: string;
}

export function PieChart({segments, size = 124, showLegend = true, ariaLabel}: PieChartProps) {
  const sum = segments.reduce((total, segment) => total + segment.value, 0);
  const total = sum || 1;

  let angle = 0;
  const stops = segments.map(segment => {
    const start = angle;
    angle += (segment.value / total) * 360;
    return `${segment.color} ${start}deg ${angle}deg`;
  });

  return (
    <figure className="nhsn-link__ds-pie">
      <div
        role="img"
        aria-label={ariaLabel ?? segments.map(segment => `${segment.label} ${segment.value}`).join(', ')}
        className="nhsn-link__ds-pie-chart"
        style={{
          width: size,
          height: size,
          background: sum > 0 ? `conic-gradient(${stops.join(',')})` : 'var(--nhsn-surface-3)'
        }}
      />
      {showLegend && (
        <figcaption className="nhsn-link__ds-pie-legend">
          {segments.map(segment => (
            <Fragment key={segment.label}>
              <span className="nhsn-link__ds-pie-legend-label">
                <span className="nhsn-link__ds-pie-dot" style={{background: segment.color}} />
                {segment.label}
              </span>
              <span>{`${segment.value} (${Math.round((segment.value / total) * 100)}%)`}</span>
            </Fragment>
          ))}
        </figcaption>
      )}
    </figure>
  );
}
