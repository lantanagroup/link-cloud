import {useId} from 'react';
import {LuRefreshCw} from 'react-icons/lu';
import {Badge} from './Badge';
import {Button} from './Button';
import type {TaskStatus} from './taskStatus';
import {SupportIcon} from './SupportIcon';
import type {SupportKind} from './SupportIcon';

export interface StepCardTask {
  /** Already translated. Also the list key, so it must be unique within the card. */
  label: string;
  status: TaskStatus;
  support?: SupportKind[];
  /** Already translated. Shown verbatim under a Not Available task. */
  requires?: string;
  /** Already translated. Shown verbatim with a refresh icon, for example "Re-check needed — Facility changed". */
  recheck?: string;
}

export type StepCardProps = {
  step: number;
  /** Builds the visible step heading, for example `n => \`STEP ${n}\``. */
  stepLabel: (step: number) => string;
  /** Already translated. */
  title: string;
  /** Already translated. */
  note?: string;
  /** Draws the connector line between task icons. */
  ordered?: boolean;
  tasks: StepCardTask[];
  /** Already translated status names; each task's icon and link are announced with its own. */
  statusLabels: Record<TaskStatus, string>;
  /** Already translated, for example "Needs EHR Mapping Analyst". Names each support icon. */
  supportLabels: Record<SupportKind, string>;
  onTaskClick?: (task: StepCardTask, index: number) => void;
} & (
  | {locked?: false; lockLabel?: string}
  | {
      locked: true;
      /** Already translated, for example "Complete previous step first". */
      lockLabel: string;
    }
);

export function StepCard({
  step,
  stepLabel,
  title,
  note,
  ordered = true,
  locked,
  lockLabel,
  tasks,
  statusLabels,
  supportLabels,
  onTaskClick
}: StepCardProps) {
  const id = useId();
  const headingId = `${id}-title`;

  return (
    <article className="nhsn-link__ds-step-card" aria-labelledby={headingId}>
      <div className="nhsn-link__ds-step-card-head">
        <div className="nhsn-link__ds-step-card-step">{stepLabel(step)}</div>
        {locked && lockLabel && <Badge tone="lock" label={lockLabel} />}
      </div>
      <h3 id={headingId} className="nhsn-link__ds-step-card-title">
        {title}
      </h3>
      {note && <p className="nhsn-link__ds-step-card-note">{note}</p>}
      <ol className="nhsn-link__ds-step-card-tasks">
        {tasks.map((task, index) => {
          const na = task.status === 'na';
          const next = tasks[index + 1];
          const lineClass =
            !ordered || !next
              ? 'nhsn-link__ds-step-card-line--none'
              : na || next.status === 'na'
                ? 'nhsn-link__ds-step-card-line--na'
                : 'nhsn-link__ds-step-card-line--ink';
          const requiresId = `${id}-${index}-requires`;
          const recheckId = `${id}-${index}-recheck`;
          const showRequires = na && Boolean(task.requires);

          return (
            <li key={task.label} className="nhsn-link__ds-step-card-task">
              <div className="nhsn-link__ds-step-card-rail">
                <Button kind="status" status={task.status} size={26} showLabel={false} label={statusLabels[task.status]} />
                <span className={`nhsn-link__ds-step-card-line ${lineClass}`} />
              </div>
              <div className="nhsn-link__ds-step-card-body">
                <div className="nhsn-link__ds-step-card-row">
                  <button
                    type="button"
                    className={`nhsn-link__ds-step-card-link${na ? ' nhsn-link__ds-step-card-link--na' : ''}`}
                    aria-disabled={na || undefined}
                    aria-describedby={
                      [showRequires && requiresId, task.recheck && recheckId].filter(Boolean).join(' ') || undefined
                    }
                    onClick={() => onTaskClick?.(task, index)}>
                    {task.label}{' '}
                    <span className="nhsn-link__visually-hidden">{statusLabels[task.status]}</span>
                  </button>
                  {task.support?.map(kind => (
                    <span
                      key={kind}
                      className={`nhsn-link__ds-step-card-support${na ? ' nhsn-link__ds-step-card-support--na' : ''}`}
                      title={supportLabels[kind]}>
                      <SupportIcon kind={kind} size={14} label={supportLabels[kind]} />
                    </span>
                  ))}
                </div>
                {showRequires && (
                  <span id={requiresId} className="nhsn-link__ds-step-card-requires">
                    {task.requires}
                  </span>
                )}
                {task.recheck && (
                  <span id={recheckId} className="nhsn-link__ds-step-card-recheck">
                    <LuRefreshCw size={12} aria-hidden="true" focusable="false" />
                    {task.recheck}
                  </span>
                )}
              </div>
            </li>
          );
        })}
      </ol>
    </article>
  );
}
