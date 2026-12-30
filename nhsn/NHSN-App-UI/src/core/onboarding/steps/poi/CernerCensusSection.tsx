import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {CernerCensusFile, SftpCredentials} from '../../../api/contracts';
import {Alert, Button, DataTable, Icon, Section, TextField, type DataTableRow} from '../../../fields';
import {ALERT_TONE, BUTTON_SIZE, BUTTON_VARIANT, FIELD_NOTE_ICON_SIZE, ICON_NAME, TEXT_FIELD_TYPE} from '../../../shared/appConstants';
import {formatTimestamp} from '../../../shared/formatTimestamp';
import type {PullOutcome} from './censusPull';
import {CensusAcknowledgement} from './CensusAcknowledgement';
import {CensusDownloadButton} from './CensusDownloadButton';
import {CERNER_FILE_COLUMN} from './constants';
import {CernerFilePreview} from './CernerFilePreview';

export interface CernerCensusSectionProps {
  outcome: PullOutcome | null;
  current: boolean;
  running: boolean;
  canRun: boolean;
  blockedReason?: string;
  credentials: SftpCredentials;
  onCredentialsChange: (credentials: SftpCredentials) => void;
  onRun: () => void;
  acknowledged: boolean;
  acknowledgeFailed: boolean;
  onAcknowledge: (checked: boolean) => void;
}

const getRowKey = (row: DataTableRow) => String(row[CERNER_FILE_COLUMN.NAME]);

export function CernerCensusSection({
  outcome,
  current,
  running,
  canRun,
  blockedReason,
  credentials,
  onCredentialsChange,
  onRun,
  acknowledged,
  acknowledgeFailed,
  onAcknowledge
}: CernerCensusSectionProps) {
  const {t, i18n} = useTranslation('onboarding');
  const [previewing, setPreviewing] = useState<CernerCensusFile | null>(null);
  const showResult = !running && outcome !== null;
  const found = showResult && current && outcome.allListsFound;
  const failed = showResult && current && !outcome.allListsFound;
  const files = outcome?.files;
  const unreadable = files?.filter(file => !file.readable) ?? [];
  const noFiles = failed && !outcome.connectionFailed && !outcome.requestFailed && files?.length === 0;
  const validatedHere = outcome?.usernameHash !== undefined;

  const toRow = (file: CernerCensusFile): DataTableRow => ({
    [CERNER_FILE_COLUMN.NAME]: file.fileName,
    [CERNER_FILE_COLUMN.PATIENTS]: file.patientCount,
    [CERNER_FILE_COLUMN.STATUS]: t(file.readable ? 'poi.cerner.files.read' : 'poi.cerner.files.unreadable'),
    [CERNER_FILE_COLUMN.PREVIEW]: (
      <Button
        label={t('poi.cerner.files.preview')}
        variant={BUTTON_VARIANT.TERTIARY}
        size={BUTTON_SIZE.SM}
        iconRight={null}
        disabled={!file.readable}
        onClick={() => setPreviewing(file)}
      />
    )
  });

  return (
    <Section
      title={t('poi.cerner.title')}
      description={t('poi.cerner.intro')}
      action={found && validatedHere && files && files.length > 0 ? <CensusDownloadButton cerner /> : undefined}>
      <div className="nhsn-link__poi-fields">
        <TextField
          label={t('poi.cerner.username')}
          value={credentials.username}
          onChange={username => onCredentialsChange({...credentials, username})}
        />
        <TextField
          label={t('poi.cerner.password')}
          type={TEXT_FIELD_TYPE.PASSWORD}
          value={credentials.password}
          onChange={password => onCredentialsChange({...credentials, password})}
        />
      </div>
      {found && (
        <Alert
          tone={ALERT_TONE.SUCCESS}
          title={t('poi.cerner.readTitle', {time: formatTimestamp(outcome.pulledOn, i18n.language)})}
          body={t('poi.cerner.readBody', {files: outcome.fileCount ?? 0, patients: outcome.patientCount ?? 0})}
        />
      )}
      {found && !validatedHere && <Alert tone={ALERT_TONE.INFO} title={t('poi.cerner.earlierTitle')} body={t('poi.cerner.earlierBody')} />}
      {unreadable.length > 0 && (
        <Alert
          tone={ALERT_TONE.WARNING}
          title={t('poi.cerner.unreadableTitle')}
          body={t('poi.cerner.unreadableBody')}
          items={unreadable.map(file => file.fileName)}
        />
      )}
      {failed && outcome.requestFailed && <Alert tone={ALERT_TONE.DANGER} title={t('poi.census.requestFailed')} body={t('poi.census.requestFailedBody')} />}
      {failed && outcome.connectionFailed && <Alert tone={ALERT_TONE.DANGER} title={t('poi.cerner.connectionFailedTitle')} body={t('poi.cerner.connectionFailedBody')} />}
      {noFiles && <Alert tone={ALERT_TONE.WARNING} title={t('poi.cerner.noFilesTitle')} body={t('poi.cerner.noFilesBody')} />}
      {showResult && !current && <Alert tone={ALERT_TONE.WARNING} title={t('poi.census.staleTitle')} body={t('poi.cerner.staleBody')} />}
      {running && (
        <p className="nhsn-link__task-hint" role="status">
          <span className="nhsn-link__ds-spin">
            <Icon name={ICON_NAME.LOADER} size={FIELD_NOTE_ICON_SIZE} />
          </span>
          {t('poi.cerner.running')}
        </p>
      )}
      <div className="nhsn-link__task-action">
        <Button
          label={t(outcome ? 'poi.cerner.again' : 'poi.cerner.action')}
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
      {current && !running && files && files.length > 0 && (
        <DataTable
          columns={[
            {key: CERNER_FILE_COLUMN.NAME, label: t('poi.cerner.files.name')},
            {key: CERNER_FILE_COLUMN.PATIENTS, label: t('poi.cerner.files.patients')},
            {key: CERNER_FILE_COLUMN.STATUS, label: t('poi.cerner.files.status')},
            {key: CERNER_FILE_COLUMN.PREVIEW, label: t('poi.cerner.files.previewColumn')}
          ]}
          rows={files.map(toRow)}
          getRowKey={getRowKey}
          emptyLabel={t('poi.cerner.noFilesTitle')}
        />
      )}
      {found && !running && (
        <CensusAcknowledgement
          label={t('poi.review.acknowledge')}
          hint={t('poi.review.hint')}
          checked={acknowledged}
          failed={acknowledgeFailed}
          unavailableReason={validatedHere ? undefined : t('poi.cerner.acknowledgeNeedsValidation')}
          confirmed={t('poi.review.confirmed')}
          onChange={onAcknowledge}
        />
      )}
      <CernerFilePreview file={previewing} readOn={outcome?.pulledOn} onClose={() => setPreviewing(null)} />
    </Section>
  );
}
