import {useTranslation} from 'react-i18next';
import {Alert, Icon, RadioGroup} from '../../../fields';
import {ALERT_TONE, FIELD_NOTE_ICON_SIZE, ICON_NAME, RADIO_GROUP_VARIANT} from '../../../shared/appConstants';
import {CENSUS_ANSWER, POI_MISMATCH_REASONS} from './constants';
import type {ReviewAnswer} from './reviewOutcome';

export interface CensusReviewProps {
  answer: ReviewAnswer | null;
  available: boolean;
  saving: boolean;
  failed: boolean;
  onAnswer: (answer: ReviewAnswer) => void;
}

export function CensusReview({answer, available, saving, failed, onAnswer}: CensusReviewProps) {
  const {t} = useTranslation('onboarding');

  return (
    <div className="nhsn-link__poi-review">
      <RadioGroup
        legend={t('poi.review.legend')}
        hint={t('poi.review.hint')}
        variant={RADIO_GROUP_VARIANT.CARDS}
        disabled={!available || saving}
        value={answer}
        onChange={value => onAnswer(value as ReviewAnswer)}
        options={[
          {value: CENSUS_ANSWER.VALID, label: t('poi.review.yes'), description: t('poi.review.yesHint'), icon: ICON_NAME.CHECK},
          {value: CENSUS_ANSWER.DOES_NOT_MATCH, label: t('poi.review.no'), description: t('poi.review.noHint'), icon: ICON_NAME.CLOSE}
        ]}
      />
      {!available && (
        <p className="nhsn-link__task-hint">
          <Icon name={ICON_NAME.INFO} size={FIELD_NOTE_ICON_SIZE} />
          {t('poi.review.unavailable')}
        </p>
      )}
      {failed && <Alert tone={ALERT_TONE.DANGER} title={t('poi.review.saveFailed')} />}
      {answer === CENSUS_ANSWER.VALID && (
        <p className="nhsn-link__task-hint" role="status">
          <Icon name={ICON_NAME.CHECK} size={FIELD_NOTE_ICON_SIZE} />
          {t('poi.review.confirmed')}
        </p>
      )}
      {answer === CENSUS_ANSWER.DOES_NOT_MATCH && (
        <Alert
          tone={ALERT_TONE.WARNING}
          title={t('poi.review.mismatchTitle')}
          body={t('poi.review.mismatchBody')}
          items={POI_MISMATCH_REASONS.map(reason => t(`poi.review.reasons.${reason}`))}
        />
      )}
    </div>
  );
}
