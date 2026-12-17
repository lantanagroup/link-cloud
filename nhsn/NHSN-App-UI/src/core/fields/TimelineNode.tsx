import {LuCheck, LuX} from 'react-icons/lu';
import {TIMELINE_NODE_STATE_CLASS} from '../shared/appConstants';

export type TimelineNodeState = 'done' | 'current' | 'fail' | 'warn' | 'idle';

export interface TimelineNodeProps {
  /** Already translated. */
  label: string;
  state?: TimelineNodeState;
  /** Already translated, for example "Not reached". Read by screen readers only, since colour alone does not say it. */
  stateLabel?: string;
  width?: string | number;
}


export function TimelineNode({label, state = 'done', stateLabel, width = '300px'}: TimelineNodeProps) {
  const Icon = state === 'done' || state === 'current' ? LuCheck : state === 'fail' ? LuX : null;

  return (
    <div
      className={`nhsn-link__ds-timeline-node ${TIMELINE_NODE_STATE_CLASS[state]}`}
      style={{width}}
      aria-current={state === 'current' ? 'step' : undefined}>
      {Icon && <Icon size={14} className="nhsn-link__ds-timeline-node-icon" aria-hidden="true" focusable="false" />}
      <span>{label}</span>
      {stateLabel && <span className="nhsn-link__visually-hidden">{stateLabel}</span>}
    </div>
  );
}
