import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {CensusListKey} from '../../../api/contracts';
import {Button} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {BUTTON_SIZE, BUTTON_VARIANT, ICON_NAME, type ButtonSize} from '../../../shared/appConstants';
import {saveBlob} from '../../../shared/saveBlob';
import {POI_EXPORT_FILE} from './constants';

export interface CensusDownloadButtonProps {
  /** One list as a CSV; leave out for all six lists as a zip. */
  listKey?: CensusListKey;
  size?: ButtonSize;
  /** Cerner: the files of the last validation instead of the six lists. One file as a CSV when `fileName` is given, otherwise all as a zip. */
  cerner?: boolean;
  fileName?: string;
}

const downloadLabelKey = (cerner: boolean, single: string | undefined) =>
  `poi.${cerner ? 'cerner.files' : 'results'}.${single ? 'downloadList' : 'downloadAll'}`;

export function CensusDownloadButton({listKey, cerner = false, fileName, size = BUTTON_SIZE.MD}: CensusDownloadButtonProps) {
  const {t, i18n} = useTranslation('onboarding');
  const client = useApiClient();
  const {notifyError} = useNotifications();
  const [busy, setBusy] = useState(false);

  const download = async () => {
    setBusy(true);
    try {
      if (cerner && fileName) {
        saveBlob(await client.exportSftpFile(fileName, i18n.language), `${POI_EXPORT_FILE.PREFIX}${fileName.replace(/\.[^.]*$/, '')}${POI_EXPORT_FILE.EXTENSION}`);
      } else if (cerner) {
        saveBlob(await client.exportAllSftpFiles(i18n.language), POI_EXPORT_FILE.ALL_FILES);
      } else if (listKey) {
        saveBlob(await client.exportPatientList(listKey, i18n.language), `${POI_EXPORT_FILE.PREFIX}${listKey}${POI_EXPORT_FILE.EXTENSION}`);
      } else {
        saveBlob(await client.exportAllPatientLists(i18n.language), POI_EXPORT_FILE.ALL);
      }
    } catch {
      notifyError(t('poi.results.downloadFailed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Button
      label={t(downloadLabelKey(cerner, fileName ?? listKey))}
      variant={BUTTON_VARIANT.SECONDARY}
      size={size}
      iconLeft={ICON_NAME.DOWNLOAD}
      iconRight={null}
      disabled={busy}
      onClick={() => void download()}
    />
  );
}
