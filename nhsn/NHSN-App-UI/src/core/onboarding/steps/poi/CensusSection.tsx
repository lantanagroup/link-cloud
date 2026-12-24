import type {ReactNode} from 'react';
import {useTranslation} from 'react-i18next';
import {Alert, Button, Icon, Section} from '../../../fields';
import {ALERT_TONE, BUTTON_VARIANT, FIELD_NOTE_ICON_SIZE, ICON_NAME} from '../../../shared/appConstants';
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

  return (
    <Section title={t('poi.census.title')} description={t('poi.census.intro')} action={found ? <CensusDownloadButton /> : undefined}>
      {found && (
        <Alert
          tone={ALERT_TONE.SUCCESS}
          title={t('poi.census.read', {time: formatTimestamp(outcome.pulledOn, i18n.language)})}
          body={t(total === undefined ? 'poi.census.allLocated' : 'poi.census.counted', {count: total, lists: listCount})}
        />
      )}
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
        <Button
          label={t(outcome ? 'poi.census.again' : 'poi.census.action')}
          variant={found ? BUTTON_VARIANT.SECONDARY : BUTTON_VARIANT.PRIMARY}
          iconLeft={found ? ICON_NAME.REFRESH : undefined}
          iconRight={null}
          disabled={!canRun || running}
          onClick={onRun}
        />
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
