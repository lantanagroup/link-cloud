import {useId, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {Band, Button} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {BUTTON_KIND, FHIR_PACKET_FILE, ICON_NAME, NEW_BUTTON_SIZE, NEW_BUTTON_VARIANT} from '../../../shared/appConstants';
import {saveBlob} from '../../../shared/saveBlob';

export interface DashboardPacketProps {
  /** Explains how the worksheets are shared and uploaded. */
  onLearnMore: () => void;
}

/**
 * The Instructions and Technical Worksheets band under the legend. Download saves the facility's
 * onboarding packet; Instructions and Upload wait for their Phase 2 endpoints and say so.
 */
export function DashboardPacket({onLearnMore}: DashboardPacketProps) {
  const {t} = useTranslation('onboarding');
  const api = useApiClient();
  const {notifyError} = useNotifications();
  const unavailableId = useId();
  const [downloading, setDownloading] = useState(false);

  const download = async () => {
    setDownloading(true);
    try {
      saveBlob(await api.exportDraft(), FHIR_PACKET_FILE);
    } catch {
      notifyError(t('dashboard.packet.downloadFailed'));
    } finally {
      setDownloading(false);
    }
  };

  return (
    <Band
      icon={ICON_NAME.FILE}
      title={t('dashboard.packet.title')}
      description={t('dashboard.packet.body')}
      learnMore={<Button kind={BUTTON_KIND.ICON} icon={ICON_NAME.INFO} label={t('dashboard.packet.learnMore')} onClick={onLearnMore} />}
      actions={
        <>
          <Button
            variant={NEW_BUTTON_VARIANT.SECONDARY}
            size={NEW_BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.DOWNLOAD}
            iconRight={null}
            label={t('dashboard.packet.download')}
            disabled={downloading}
            onClick={() => void download()}
          />
          <Button
            variant={NEW_BUTTON_VARIANT.TERTIARY}
            size={NEW_BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.FILE}
            iconRight={null}
            label={t('dashboard.packet.instructions')}
            disabled
            ariaDescribedBy={unavailableId}
            onClick={() => undefined}
          />
          <Button
            variant={NEW_BUTTON_VARIANT.TERTIARY}
            size={NEW_BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.UPLOAD}
            iconRight={null}
            label={t('dashboard.packet.upload')}
            disabled
            ariaDescribedBy={unavailableId}
            onClick={() => undefined}
          />
          <span id={unavailableId} className="nhsn-link__dashboard-unavailable">
            {t('dashboard.notAvailableYet')}
          </span>
        </>
      }
    />
  );
}
