import {useTranslation} from 'react-i18next';
import type {PoiTaskValues} from '../../../api/contracts';
import {Checkbox, Section, TextField} from '../../../fields';
import type {FieldBinding} from '../../tasks/useTaskForm';
import {REMOVE_FILES_DEFAULT, SFTP_DEFAULT_PORT} from './constants';
import {CernerInstructions} from './CernerInstructions';
import {sftpPortText, type PortDraft} from './sftpPort';

export interface SftpLocationFieldsProps {
  values: PoiTaskValues;
  host: FieldBinding<string | undefined>;
  directory: FieldBinding<string | undefined>;
  removeFiles: FieldBinding<boolean | undefined>;
  portDraft: PortDraft;
  portError?: string;
  onPortChange: (text: string) => void;
  onPortBlur: () => void;
}

export function SftpLocationFields({values, host, directory, removeFiles, portDraft, portError, onPortChange, onPortBlur}: SftpLocationFieldsProps) {
  const {t} = useTranslation('onboarding');

  return (
    <Section title={t('poi.sftp.title')} description={t('poi.sftp.description')}>
      <CernerInstructions />
      <div className="nhsn-link__poi-fields">
        <TextField
          label={t('poi.sftp.host')}
          value={host.value ?? ''}
          placeholder={t('poi.sftp.hostPlaceholder')}
          required
          error={host.error}
          onChange={host.onChange}
          onBlur={host.onBlur}
        />
        <TextField
          label={t('poi.sftp.port')}
          value={sftpPortText(values.sftpPort, portDraft)}
          placeholder={SFTP_DEFAULT_PORT}
          required
          error={portError}
          onChange={onPortChange}
          onBlur={onPortBlur}
        />
      </div>
      <TextField
        label={t('poi.sftp.directory')}
        value={directory.value ?? ''}
        placeholder={t('poi.sftp.directoryPlaceholder')}
        required={false}
        optional={t('tasks.page.optional')}
        hint={t('poi.sftp.directoryHint')}
        error={directory.error}
        onChange={directory.onChange}
        onBlur={directory.onBlur}
      />
      <Checkbox
        label={t('poi.sftp.removeFiles')}
        hint={t('poi.sftp.removeFilesHint')}
        checked={removeFiles.value ?? REMOVE_FILES_DEFAULT}
        onChange={removeFiles.onCommit}
      />
    </Section>
  );
}
