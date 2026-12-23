import {useTranslation} from 'react-i18next';
import {Alert, Button, Chip} from '../../fields';
import {ALERT_TONE, CHIP_TONE, ICON_NAME, BUTTON_SIZE, BUTTON_VARIANT} from '../../shared/appConstants';
import type {EditingBannerProps} from './types';
import './EditingBanner.css';

export function EditingBanner({remaining, pendingAction, complete, dependents, onUndo}: EditingBannerProps) {
  const {t} = useTranslation('onboarding');

  const lead = complete
    ? t('tasks.edit.noneAffected')
    : remaining > 0
      ? t('tasks.edit.incomplete', {count: remaining})
      : t('tasks.edit.incompleteAction', {action: pendingAction});

  return (
    <div className="nhsn-link__editing">
      <Alert
        tone={ALERT_TONE.WARNING}
        icon={ICON_NAME.EDIT}
        title={t('tasks.edit.title')}
        body={t('tasks.edit.body')}
        details={
          <>
            <p className="nhsn-link__editing-lead">{lead}</p>
            {!complete && (
              <ul className="nhsn-link__editing-list">
                {dependents.map(task => (
                  <li key={task}>
                    <Chip tone={CHIP_TONE.LOCKED} label={t('tasks.edit.blocked')} />
                    <span>
                      <strong>{t(`tasks.titles.${task}`)}</strong> {t('tasks.edit.blockedWhy')}
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </>
        }>
        <Button
          variant={BUTTON_VARIANT.SECONDARY}
          size={BUTTON_SIZE.SM}
          iconLeft={ICON_NAME.REFRESH}
          iconRight={null}
          label={t('tasks.edit.undo')}
          onClick={onUndo}
        />
      </Alert>
    </div>
  );
}
