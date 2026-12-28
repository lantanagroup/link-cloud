import {useTranslation} from 'react-i18next';
import {Alert, Checkbox, Icon} from '../../../fields';
import {ALERT_TONE, FIELD_NOTE_ICON_SIZE, ICON_NAME} from '../../../shared/appConstants';

export interface CensusAcknowledgementProps {
  label: string;
  hint: string;
  checked: boolean;
  failed: boolean;
  /** Already translated: why the box cannot be ticked yet. */
  unavailableReason?: string;
  /** Already translated: shown while ticked. */
  confirmed?: string;
  onChange: (checked: boolean) => void;
}

/** The "I acknowledge the results are accurate" box that closes the census step. */
export function CensusAcknowledgement({label, hint, checked, failed, unavailableReason, confirmed, onChange}: CensusAcknowledgementProps) {
  const {t} = useTranslation('onboarding');

  return (
    <div className="nhsn-link__poi-review">
      <Checkbox
        label={label}
        hint={hint}
        required
        checked={checked}
        disabled={unavailableReason !== undefined}
        onChange={onChange}
      />
      {unavailableReason && (
        <p className="nhsn-link__task-hint">
          <Icon name={ICON_NAME.INFO} size={FIELD_NOTE_ICON_SIZE} />
          {unavailableReason}
        </p>
      )}
      {failed && <Alert tone={ALERT_TONE.DANGER} title={t('poi.review.saveFailed')} />}
      {checked && confirmed && (
        <p className="nhsn-link__task-hint" role="status">
          <Icon name={ICON_NAME.CHECK} size={FIELD_NOTE_ICON_SIZE} />
          {confirmed}
        </p>
      )}
    </div>
  );
}
