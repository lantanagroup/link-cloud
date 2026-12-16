import {useId, useMemo} from 'react';
import {FormRadioGroup} from '@nhsn/nhsn-react-core';
import {toRenderProps, valueOf} from './fieldProps';

export interface SegmentedProps {
  /** Already translated. Each string is both the option's label and its value. */
  options: string[];
  value: string;
  onChange: (value: string) => void;
  width?: string | number;
  /** Already translated. Names the radio group. */
  ariaLabel: string;
}

export function Segmented({options, value, onChange, width = '620px', ariaLabel}: SegmentedProps) {
  const id = useId();
  const data = useMemo(() => options.map(option => ({label: option, value: option})), [options]);

  return (
    <div className="nhsn-link__ds-segmented nhsn-link__ds-core-segmented" style={{width}}>
      <FormRadioGroup
        {...toRenderProps(
          {id, label: ariaLabel, value: value || options[0], required: false},
          {
            data,
            layout: 'horizontal',
            onChange: (event: unknown) => onChange(valueOf<string>(event))
          }
        )}
      />
    </div>
  );
}
