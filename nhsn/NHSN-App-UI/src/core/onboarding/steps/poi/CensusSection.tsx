import type {ReactNode} from 'react';
import {useTranslation} from 'react-i18next';
import {Alert, Button, Icon, Section} from '../../../fields';
import {ALERT_TONE, BUTTON_SIZE, BUTTON_VARIANT, FIELD_NOTE_ICON_SIZE, ICON_NAME} from '../../../shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {formatTimestamp} from '../../../shared/formatTimestamp';
import {CensusDownloadButton} from './CensusDownloadButton';
import {emptyListKeys, totalPatients, type PullOutcome} from './censusPull';

export interface CensusSectionProps {
  outcome: PullOutcome | null;
  current: boolean;
  running: boolean;
  canRun: boolean;
  blockedReason?: string;
  onRun: () => void;
  children?: ReactNode;
}

export function CensusSection({outcome, current, running, canRun, blockedReason, onRun, children}: CensusSectionProps) {
  const {t, i18n} = useTranslation('onboarding');
  const showResult = !running && outcome !== null;
  const found = showResult && current && outcome.allListsFound;
  const failed = showResult && current && !outcome.allListsFound;
  const total = outcome ? totalPatients(outcome) : undefined;
  const empty = found ? emptyListKeys(outcome) : [];
  const listCount = CENSUS_LIST_KEYS.length;
  const again = (
    <Button
      label={t('poi.census.again')}
      variant={BUTTON_VARIANT.TERTIARY}
      size={BUTTON_SIZE.SM}
      iconLeft={ICON_NAME.REFRESH}
      iconRight={null}
      disabled={!canRun || running}
      onClick={onRun}
    />
  );
  const readLine =
    found &&
    [t('poi.census.read', {time: formatTimestamp(outcome.pulledOn, i18n.language)}), t(total === undefined ? 'poi.census.allLocated' : 'poi.census.counted', {count: total, lists: listCount})].join(' · ');

  return (
    <Section
      title={found ? t('poi.census.title') : t('poi.census.action')}
      description={readLine ? `${readLine} ${t('poi.census.check')}` : t('poi.census.intro')}
      action={
        found ? (
          <div className="nhsn-link__poi-census-actions">
            {again}
            <CensusDownloadButton />
          </div>
        ) : undefined
      }>
      {empty.length > 0 && (
        <Alert
          tone={ALERT_TONE.WARNING}
          title={t('poi.census.emptyTitle')}
          body={t('poi.census.emptyBody')}
          items={empty.map(key => t(`poi.lists.labels.${key}`))}
        />
      )}
      {failed && outcome.requestFailed && <Alert tone={ALERT_TONE.DANGER} title={t('poi.census.requestFailed')} body={t('poi.census.requestFailedBody')} />}
      {failed && !outcome.requestFailed && (
        <Alert
          tone={ALERT_TONE.DANGER}
          title={t('poi.census.notFoundTitle')}
          body={t(outcome.failedListKey ? 'poi.census.notFoundBody' : 'poi.census.notFoundUnknown', {
            list: outcome.failedListKey ? t(`poi.lists.labels.${outcome.failedListKey}`) : ''
          })}
        />
      )}
      {showResult && !current && <Alert tone={ALERT_TONE.WARNING} title={t('poi.census.staleTitle')} body={t('poi.census.staleBody')} />}
      {running && (
        <p className="nhsn-link__task-hint" role="status">
          <span className="nhsn-link__ds-spin">
            <Icon name={ICON_NAME.LOADER} size={FIELD_NOTE_ICON_SIZE} />
          </span>
          {t('poi.census.running')}
        </p>
      )}
      <div className="nhsn-link__task-action">
        {!found && (
          <Button
            label={t(outcome ? 'poi.census.again' : 'poi.census.action')}
            variant={BUTTON_VARIANT.PRIMARY}
            iconRight={null}
            disabled={!canRun || running}
            onClick={onRun}
          />
        )}
        {blockedReason && !running && (
          <p className="nhsn-link__task-hint">
            <Icon name={ICON_NAME.INFO} size={FIELD_NOTE_ICON_SIZE} />
            {blockedReason}
          </p>
        )}
      </div>
      {children}
    </Section>
  );
}
