import {useId, useMemo} from 'react';
import {FormRadioGroup} from '@nhsn/nhsn-react-core';
import {toRenderProps, valueOf} from './fieldProps';

export interface YesNoProps {
  /** Already translated. */
  question: string;
  /** `null` means unanswered; there is no default answer. */
  value: boolean | null;
  onChange: (value: boolean) => void;
  required?: boolean;
  size?: 'md' | 'sm';
  error?: string;
  disabled?: boolean;
  /** Already translated. */
  yesLabel: string;
  /** Already translated. */
  noLabel: string;
}

const ANSWER = {
  YES: 'yes',
  NO: 'no'
} as const;

type Answer = (typeof ANSWER)[keyof typeof ANSWER];

export function YesNo({
  question,
  value,
  onChange,
  required = true,
  size = 'md',
  error,
  disabled = false,
  yesLabel,
  noLabel
}: YesNoProps) {
  const id = useId();
  const data = useMemo(
    () => [
      {label: yesLabel, value: ANSWER.YES},
      {label: noLabel, value: ANSWER.NO}
    ],
    [yesLabel, noLabel]
  );
  const answer: Answer | undefined = value === null ? undefined : value ? ANSWER.YES : ANSWER.NO;

  return (
    <div className={`nhsn-link__ds-yesno nhsn-link__ds-core-field${size === 'sm' ? ' nhsn-link__ds-core-yesno--sm' : ''}`}>
      <FormRadioGroup
        {...toRenderProps(
          {id, label: question, value: answer, error, required, disabled},
          {
            data,
            layout: 'horizontal',
            onChange: (event: unknown) => onChange(valueOf<Answer>(event) === ANSWER.YES)
          }
        )}
      />
    </div>
  );
}
