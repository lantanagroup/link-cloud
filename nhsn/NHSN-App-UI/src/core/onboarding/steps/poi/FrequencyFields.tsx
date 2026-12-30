import {useId} from 'react';
import {useTranslation} from 'react-i18next';
import {GroupFrame, NumberStepper, Section} from '../../../fields';
import {FREQUENCY_LIMITS, FREQUENCY_MESSAGE_VALUES, FREQUENCY_PARTS, MINUTES_STEP} from './constants';
import {changeFrequencyPart, frequencyBoxes, frequencyParts, type FrequencyDraft, type FrequencyPart} from './frequency';

export interface FrequencyFieldsProps {
  cerner?: boolean;
  duration: string | undefined;
  draft: FrequencyDraft;
  onChange: (duration: string | undefined, draft: FrequencyDraft) => void;
  onBlur: () => void;
  error?: string;
  partErrors: Readonly<Record<FrequencyPart, string | undefined>>;
}

export function FrequencyFields({cerner = false, duration, draft, onChange, onBlur, error, partErrors}: FrequencyFieldsProps) {
  const {t} = useTranslation('onboarding');
  const id = useId();
  const boxes = frequencyBoxes(duration, draft);
  const title = t('poi.frequency.title');
  const current = frequencyParts(duration);
  const currentText =
    current &&
    t('poi.frequency.current', {value: [current.hours && `${current.hours} h`, current.minutes && `${current.minutes} min`].filter(Boolean).join(' ')});

  return (
    <Section title={title} required description={[t(cerner ? 'poi.frequency.hintCerner' : 'poi.frequency.hint', FREQUENCY_MESSAGE_VALUES), currentText].filter(Boolean).join(' ')}>
      <GroupFrame id={id} legend={title} legendHidden required error={error}>
        <div className="nhsn-link__poi-fields nhsn-link__poi-fields--pair">
          {FREQUENCY_PARTS.map(part => {
            const label = t(`poi.frequency.${part}`);
            return (
              <NumberStepper
                key={part}
                label={label}
                value={boxes[part]}
                onChange={value => {
                  const next = changeFrequencyPart(duration, draft, part, value);
                  onChange(next.duration, next.draft);
                }}
                onBlur={onBlur}
                min={FREQUENCY_LIMITS[part].min}
                step={part === 'minutes' ? MINUTES_STEP : undefined}
                max={FREQUENCY_LIMITS[part].max}
                error={partErrors[part]}
                decreaseLabel={t('server.decrease', {field: label})}
                increaseLabel={t('server.increase', {field: label})}
              />
            );
          })}
        </div>
      </GroupFrame>
    </Section>
  );
}
