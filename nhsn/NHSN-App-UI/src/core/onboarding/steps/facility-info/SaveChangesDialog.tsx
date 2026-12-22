import {useTranslation} from 'react-i18next';
import {LuCheck, LuX} from 'react-icons/lu';
import {Button, Dialog} from '../../../fields';
import {BUTTON_VARIANT} from '../../../shared/appConstants';
import {FACILITY_BLOCKED_TASKS} from './facilityInfo.constants';

export interface SaveChangesDialogProps {
  open: boolean;
  /** Everything required is filled in, so saving affects no other task. */
  complete: boolean;
  onKeepEditing: () => void;
  onDiscard: () => void;
  onSave: () => void;
}

export function SaveChangesDialog({open, complete, onKeepEditing, onDiscard, onSave}: SaveChangesDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);

  return (
    <Dialog
      open={open}
      title={t('facilityDetails.leave.title', {task: t('dashboard.tasks.facility')})}
      closeLabel={t('common:actions.close')}
      onClose={onKeepEditing}
      footer={
        <>
          <Button label={t('facilityDetails.leave.keepEditing')} variant={BUTTON_VARIANT.TERTIARY} iconRight={null} onClick={onKeepEditing} />
          <Button
            label={t('facilityDetails.leave.discard')}
            variant={BUTTON_VARIANT.OUTLINE}
            iconLeft={LuX}
            iconRight={null}
            onClick={onDiscard}
          />
          <Button label={t('facilityDetails.leave.save')} iconLeft={LuCheck} iconRight={null} onClick={onSave} />
        </>
      }>
      <p>{t('facilityDetails.leave.body')}</p>
      {complete ? (
        <p>{t('facilityDetails.editing.noImpact')}</p>
      ) : (
        <>
          <p>
            <b>{t('facilityDetails.leave.ifYouSave')}</b>
          </p>
          <ul>
            {FACILITY_BLOCKED_TASKS.map(task => (
              <li key={task}>{t('facilityDetails.editing.blockedItem', {name: t(`dashboard.tasks.${task}`)})}</li>
            ))}
          </ul>
        </>
      )}
    </Dialog>
  );
}
