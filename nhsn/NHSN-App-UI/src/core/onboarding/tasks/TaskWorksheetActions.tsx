import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../api/ApiClientContext';
import {Button} from '../../fields';
import {
  BUTTON_SIZE,
  BUTTON_VARIANT,
  I18N_NS_ONBOARDING,
  ICON_NAME,
  WORKSHEET_DOWNLOAD_FAILED_KEY,
  type WorksheetDownload
} from '../../shared/appConstants';
import {useFileDownload} from '../../shared/useFileDownload';

export interface TaskWorksheetActionsProps {
  worksheet: WorksheetDownload;
  onUpload?: () => void;
}

export function TaskWorksheetActions({worksheet, onUpload}: TaskWorksheetActionsProps) {
  const {t, i18n} = useTranslation(I18N_NS_ONBOARDING);
  const api = useApiClient();
  const {downloading, download} = useFileDownload();

  return (
    <>
      <Button
        label={t('tasks.page.downloadWorksheet')}
        variant={BUTTON_VARIANT.TERTIARY}
        size={BUTTON_SIZE.SM}
        iconLeft={ICON_NAME.DOWNLOAD}
        iconRight={null}
        disabled={downloading}
        onClick={() =>
          void download(
            () => api.getWorksheet(worksheet.id, i18n.language),
            t(worksheet.fileNameKey),
            t(WORKSHEET_DOWNLOAD_FAILED_KEY)
          )
        }
      />
      <Button
        label={t('tasks.page.uploadWorksheet')}
        variant={BUTTON_VARIANT.TERTIARY}
        size={BUTTON_SIZE.SM}
        iconLeft={ICON_NAME.UPLOAD}
        iconRight={null}
        onClick={() => onUpload?.()}
      />
    </>
  );
}
