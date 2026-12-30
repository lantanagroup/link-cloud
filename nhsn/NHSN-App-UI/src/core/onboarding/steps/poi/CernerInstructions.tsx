import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {Alert, Button} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {ALERT_TONE, BUTTON_VARIANT, ICON_NAME} from '../../../shared/appConstants';
import {saveBlob} from '../../../shared/saveBlob';
import {CERNER_INSTRUCTIONS_FILE, CERNER_VENDOR} from './constants';

export function CernerInstructions() {
  const {t} = useTranslation('onboarding');
  const client = useApiClient();
  const {notifyError} = useNotifications();
  const [busy, setBusy] = useState(false);

  const download = async () => {
    setBusy(true);
    try {
      saveBlob(await client.getCensusInstructionsPdf(CERNER_VENDOR), CERNER_INSTRUCTIONS_FILE);
    } catch {
      notifyError(t('poi.sftp.instructionsFailed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Alert tone={ALERT_TONE.INFO} title={t('poi.sftp.instructionsTitle')} body={t('poi.sftp.instructionsBody')}>
      <Button
        label={t('poi.sftp.instructionsAction')}
        variant={BUTTON_VARIANT.SECONDARY}
        iconLeft={ICON_NAME.DOWNLOAD}
        iconRight={null}
        disabled={busy}
        onClick={() => void download()}
      />
    </Alert>
  );
}
