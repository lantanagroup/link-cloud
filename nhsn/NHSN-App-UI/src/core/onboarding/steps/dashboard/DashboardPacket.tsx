import {useId} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {Band, Button} from '../../../fields';
import {BUTTON_KIND, ICON_NAME, BUTTON_SIZE, BUTTON_VARIANT, WORKSHEET_DOWNLOAD} from '../../../shared/appConstants';
import {useFileDownload} from '../../../shared/useFileDownload';

export interface DashboardPacketProps {
  /** Explains how the worksheets are shared and uploaded. */
  onLearnMore: () => void;
  locked?: boolean;
}

/**
 * The Instructions and Technical Worksheets band under the legend. Download saves the facility's
 * onboarding packet; Instructions and Upload wait for their Phase 2 endpoints and say so.
 */
export function DashboardPacket({onLearnMore, locked = false}: DashboardPacketProps) {
  const {t, i18n} = useTranslation('onboarding');
  const api = useApiClient();
  const {downloading, download} = useFileDownload();
  const unavailableId = useId();
  const lockedId = useId();

  return (
    <Band
      icon={ICON_NAME.FILE}
      title={t('dashboard.packet.title')}
      description={t('dashboard.packet.body')}
      learnMore={<Button kind={BUTTON_KIND.ICON} icon={ICON_NAME.INFO} label={t('dashboard.packet.learnMore')} onClick={onLearnMore} />}
      actions={
        <>
          <Button
            variant={BUTTON_VARIANT.SECONDARY}
            size={BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.DOWNLOAD}
            iconRight={null}
            label={t('dashboard.packet.download')}
            disabled={downloading || locked}
            ariaDescribedBy={locked ? lockedId : undefined}
            onClick={() =>
              void download(
                () => api.getWorksheet(WORKSHEET_DOWNLOAD.FULL.id, i18n.language),
                t(WORKSHEET_DOWNLOAD.FULL.fileNameKey),
                t('dashboard.packet.downloadFailed')
              )
            }
          />
          <Button
            variant={BUTTON_VARIANT.TERTIARY}
            size={BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.FILE}
            iconRight={null}
            label={t('dashboard.packet.instructions')}
            disabled
            ariaDescribedBy={unavailableId}
            onClick={() => undefined}
          />
          <Button
            variant={BUTTON_VARIANT.TERTIARY}
            size={BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.UPLOAD}
            iconRight={null}
            label={t('dashboard.packet.upload')}
            disabled
            ariaDescribedBy={locked ? lockedId : unavailableId}
            onClick={() => undefined}
          />
          <span id={locked ? lockedId : unavailableId} className="nhsn-link__dashboard-unavailable">
            {locked ? t('dashboard.packet.locked') : t('dashboard.notAvailableYet')}
          </span>
        </>
      }
    />
  );
}
