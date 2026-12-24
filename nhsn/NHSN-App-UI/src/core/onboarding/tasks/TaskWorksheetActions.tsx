import {useTranslation} from 'react-i18next';
import {Button} from '../../fields';
import {BUTTON_SIZE, BUTTON_VARIANT, ICON_NAME} from '../../shared/appConstants';

export interface TaskWorksheetActionsProps {
  onDownload?: () => void;
  onUpload?: () => void;
}

/** A task page header's "Download worksheet" and "Upload worksheet" buttons. */
export function TaskWorksheetActions({onDownload, onUpload}: TaskWorksheetActionsProps) {
  const {t} = useTranslation('onboarding');

  return (
    <>
      <Button
        label={t('tasks.page.downloadWorksheet')}
        variant={BUTTON_VARIANT.TERTIARY}
        size={BUTTON_SIZE.SM}
        iconLeft={ICON_NAME.DOWNLOAD}
        iconRight={null}
        onClick={() => onDownload?.()}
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
