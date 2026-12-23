import {useId, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {GroupFrame, NumberStepper, Tooltip} from '../../../fields';
import {FIELD_NOTE_TONE} from '../../../shared/appConstants';
import {changeLagPart, isZeroLag, lagParts} from './lag';
import {LAG_LIMITS, LAG_PART, LAG_PARTS} from './constants';
import type {LagFieldsProps, LagPart} from './types';

export function LagFields({duration, draft, onChange, onBlur, error, partErrors}: LagFieldsProps) {
  const {t} = useTranslation('onboarding');
  const id = useId();
  const [visited, setVisited] = useState(false);
  const parts = lagParts(duration);
  const title = t('server.lag.title');
  const zeroNote = visited && isZeroLag(duration, draft) ? {tone: FIELD_NOTE_TONE.WARNING, text: t('server.lag.zeroWarning')} : undefined;

  const change = (part: LagPart, value: number | '') => {
    const next = changeLagPart(duration, draft, part, value);
    onChange(next.duration, next.draft);
  };

  const blur = () => {
    setVisited(true);
    onBlur();
  };

  return (
    <GroupFrame
      id={id}
      legend={title}
      required
      optional={t('server.lag.limit')}
      info={<Tooltip label={t('server.moreAbout', {field: title})} text={t('server.lag.tooltip')} />}
      hint={t('server.lag.info')}
      error={error}>
      <div className="nhsn-link__server-fields nhsn-link__server-fields--three">
        {LAG_PARTS.map(part => {
          const label = t(`server.lag.${part}`);
          return (
            <NumberStepper
              key={part}
              label={label}
              value={draft[part] ?? parts[part]}
              onChange={value => change(part, value)}
              onBlur={blur}
              min={LAG_LIMITS[part].min}
              max={LAG_LIMITS[part].max}
              error={partErrors[part]}
              note={part === LAG_PART.MINUTES ? zeroNote : undefined}
              decreaseLabel={t('server.decrease', {field: label})}
              increaseLabel={t('server.increase', {field: label})}
            />
          );
        })}
      </div>
    </GroupFrame>
  );
}
