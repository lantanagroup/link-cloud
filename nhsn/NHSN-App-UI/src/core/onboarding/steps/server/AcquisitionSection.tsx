import {useId} from 'react';
import {Trans, useTranslation} from 'react-i18next';
import {GroupFrame, Icon, NumberStepper, Section, TextField, Tooltip} from '../../../fields';
import {FIELD_NOTE_ICON_SIZE, ICON_NAME, TEXT_FIELD_TYPE} from '../../../shared/appConstants';
import {MAX_CONCURRENT_REQUESTS_RANGE, MAX_RETRIES_RANGE} from '../../tasks/rules';
import {useFacilityTimeZone} from '../../tasks/TaskPage';
import {LagFields} from './LagFields';
import {PULL_WINDOW, RECOMMENDED} from './constants';
import {pullWindowState} from './pullWindow';
import type {AcquisitionSectionProps, CountFieldProps} from './types';

export function AcquisitionSection({concurrent, retries, minPull, maxPull, lag}: AcquisitionSectionProps) {
  const {t} = useTranslation('onboarding');
  const pullId = useId();
  const optional = t('tasks.page.optional');
  const windowState = pullWindowState(minPull.value, maxPull.value);
  const timeZone = useFacilityTimeZone();

  return (
    <Section
      title={t('server.acquisition.title')}
      description={t('server.acquisition.body')}
      info={<Tooltip label={t('server.moreAbout', {field: t('server.acquisition.title')})} text={t('server.acquisition.info')} />}>
      <div className="nhsn-link__server-fields">
        <CountField
          label={t('server.acquisition.maxConc')}
          binding={concurrent}
          limits={MAX_CONCURRENT_REQUESTS_RANGE}
          recommended={RECOMMENDED.MAX_CONCURRENT}
          info={t('server.acquisition.maxConcInfo', MAX_CONCURRENT_REQUESTS_RANGE)}
        />
        <CountField
          label={t('server.acquisition.maxRetries')}
          binding={retries}
          limits={MAX_RETRIES_RANGE}
          recommended={RECOMMENDED.MAX_RETRIES}
          info={t('server.acquisition.maxRetriesInfo', MAX_RETRIES_RANGE)}
          optional={optional}
        />
      </div>

      <hr className="nhsn-link__server-divider" />

      <GroupFrame id={pullId} legend={t('server.acquisition.pullTitle')} required={false} optional={optional} hint={t('server.acquisition.hint')}>
        <div className="nhsn-link__server-fields nhsn-link__server-fields--pull">
          <TextField
            label={t('server.acquisition.minPull')}
            type={TEXT_FIELD_TYPE.TIME}
            value={minPull.value ?? ''}
            onChange={value => minPull.onChange(value || undefined)}
            onBlur={minPull.onBlur}
            required={false}
            optional={optional}
            error={minPull.error}
          />
          <TextField
            label={t('server.acquisition.maxPull')}
            type={TEXT_FIELD_TYPE.TIME}
            value={maxPull.value ?? ''}
            onChange={value => maxPull.onChange(value || undefined)}
            onBlur={maxPull.onBlur}
            required={false}
            optional={optional}
            error={maxPull.error}
          />
        </div>
        <p className="nhsn-link__server-readout" aria-live="polite">
          <Icon name={ICON_NAME.CLOCK} size={FIELD_NOTE_ICON_SIZE} />
          <span>
            {windowState === PULL_WINDOW.SET ? (
              <Trans
                t={t}
                i18nKey={timeZone ? 'server.acquisition.window.setInZone' : 'server.acquisition.window.set'}
                values={{start: minPull.value, end: maxPull.value, timeZone}}
                tOptions={{interpolation: {escapeValue: false}}}
                components={{b: <strong />}}
              />
            ) : (
              t(`server.acquisition.window.${windowState}`)
            )}
          </span>
        </p>
      </GroupFrame>

      <hr className="nhsn-link__server-divider" />

      <LagFields {...lag} />
    </Section>
  );
}

function CountField({label, binding, limits, recommended, info, optional}: CountFieldProps) {
  const {t} = useTranslation('onboarding');

  return (
    <NumberStepper
      label={label}
      value={binding.value ?? ''}
      onChange={value => binding.onChange(value === '' ? undefined : value)}
      onBlur={binding.onBlur}
      min={limits.min}
      max={limits.max}
      required={!optional}
      optional={optional}
      hint={t('server.acquisition.recommended', {value: recommended})}
      info={<Tooltip label={t('server.moreAbout', {field: label})} text={info} />}
      error={binding.error}
      decreaseLabel={t('server.decrease', {field: label})}
      increaseLabel={t('server.increase', {field: label})}
    />
  );
}
