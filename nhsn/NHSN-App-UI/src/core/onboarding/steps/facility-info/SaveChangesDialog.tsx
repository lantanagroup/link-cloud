import {useTranslation} from 'react-i18next';
import {LuCheck, LuX} from 'react-icons/lu';
import {Button, Dialog} from '../../../fields';
import {BUTTON_VARIANT} from '../../../shared/appConstants';
import {BlockedTaskList} from './BlockedTaskList';

export interface SaveChangesDialogProps {
  open: boolean;
  /** Everything required is filled in, so saving affects no other task. */
  complete: boolean;
  /** The save or the move is under way; the buttons wait for it. */
  busy: boolean;
  onKeepEditing: () => void;
  onDiscard: () => void;
  onSave: () => void;
}

export function SaveChangesDialog({open, complete, busy, onKeepEditing, onDiscard, onSave}: SaveChangesDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);

  return (
    <Dialog
      open={open}
      title={t('facilityDetails.leave.title', {
        task: t('dashboard.tasks.facility')
      })}
      closeLabel={t('common:actions.close')}
      onClose={onKeepEditing}
      footer={
        <>
          <Button
            label={t('facilityDetails.leave.keepEditing')}
            variant={BUTTON_VARIANT.TERTIARY}
            iconRight={null}
            disabled={busy}
            onClick={onKeepEditing}
          />
          <Button
            label={t('facilityDetails.leave.discard')}
            variant={BUTTON_VARIANT.OUTLINE}
            iconLeft={LuX}
            iconRight={null}
            disabled={busy}
            onClick={onDiscard}
          />
          <Button label={t('facilityDetails.leave.save')} iconLeft={LuCheck} iconRight={null} disabled={busy} onClick={onSave} />
        </>
      }
    >
      <p>{t('facilityDetails.leave.body')}</p>
      {complete ? (
        <p>{t('facilityDetails.editing.noImpact')}</p>
      ) : (
        <>
          <p>
            <b>{t('facilityDetails.leave.ifYouSave')}</b>
          </p>
          <BlockedTaskList />
        </>
      )}
    </Dialog>
  );
}
