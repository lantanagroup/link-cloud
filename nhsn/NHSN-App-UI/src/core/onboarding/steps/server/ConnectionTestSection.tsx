import {useTranslation} from 'react-i18next';
import {Alert, Button, Icon, Section, Tooltip} from '../../../fields';
import {
  ALERT_TONE,
  FIELD_NOTE_ICON_SIZE,
  FHIR_ERRORS_FILE,
  ICON_NAME,
  BUTTON_VARIANT,
  TEXT_FILE_TYPE
} from '../../../shared/appConstants';
import {saveBlob} from '../../../shared/saveBlob';
import type {ConnectionTestSectionProps} from './types';
import {INVALID_BASE_URL_MESSAGE_KEY} from './constants';
import {connectionErrorReport, formatTestedAt} from './connection';

export function ConnectionTestSection({
  outcome,
  recheck,
  tested,
  testing,
  cancelled,
  cancelledTooLate,
  canTest,
  blockedReason,
  onTest,
  onCancel
}: ConnectionTestSectionProps) {
  const {t, i18n} = useTranslation('onboarding');
  const showResult = !testing && !cancelled;
  const passed = showResult && outcome?.success === true;
  const invalidUrl = outcome?.messageKey === INVALID_BASE_URL_MESSAGE_KEY;
  const reportable = outcome !== null && !outcome.success && !outcome.requestFailed && !invalidUrl;

  const downloadErrors = () => {
    if (outcome) {
      saveBlob(new Blob([connectionErrorReport(outcome, t, i18n.language)], {type: TEXT_FILE_TYPE}), FHIR_ERRORS_FILE);
    }
  };

  return (
    <Section
      title={t('server.test.title')}
      description={t('server.test.body')}
      info={<Tooltip label={t('server.moreAbout', {field: t('server.test.title')})} text={t('server.test.info')} />}>
      {showResult && cancelledTooLate && outcome && (
        <Alert tone={ALERT_TONE.INFO} title={t('server.test.tooLate')} body={t('server.test.tooLateBody')} />
      )}
      {passed && (
        <Alert
          tone={ALERT_TONE.SUCCESS}
          title={t('server.test.success')}
          body={t('server.test.testedAt', {time: formatTestedAt(outcome.testedOn, i18n.language)})}
        />
      )}
      {showResult && recheck && <Alert tone={ALERT_TONE.WARNING} title={t(`server.test.recheck.${recheck}`)} body={t('server.test.recheckBody')} />}
      {showResult && outcome && !outcome.success && (
        <Alert
          tone={ALERT_TONE.DANGER}
          title={outcome.requestFailed ? t('server.test.requestFailed') : t('server.test.failed')}
          body={outcome.requestFailed ? undefined : t(invalidUrl ? 'server.test.invalidUrl' : 'server.test.troubleshootBody')}
          details={
            reportable &&
            outcome.detail && (
              <p className="nhsn-link__server-test-detail">
                <span className="nhsn-link__server-test-detail-label">{t('server.test.serverMessage')}</span>
                {outcome.detail}
              </p>
            )
          }>
          {reportable && (
            <Button
              label={t('server.test.downloadErrors')}
              variant={BUTTON_VARIANT.SECONDARY}
              iconLeft={ICON_NAME.DOWNLOAD}
              iconRight={null}
              onClick={downloadErrors}
            />
          )}
        </Alert>
      )}
      {cancelled && (
        <Alert tone={ALERT_TONE.INFO} title={t('server.test.cancelled')} body={t('server.test.cancelledBody')} />
      )}
      {testing && (
        <p className="nhsn-link__server-hint nhsn-link__server-hint--testing" role="status">
          <span className="nhsn-link__ds-spin">
            <Icon name={ICON_NAME.LOADER} size={FIELD_NOTE_ICON_SIZE} />
          </span>
          {t('server.test.testing')}
        </p>
      )}
      <div className="nhsn-link__server-test-action">
        <Button
          label={t(testing ? 'server.test.cancel' : tested || cancelled ? 'server.test.again' : 'server.test.action')}
          variant={passed || testing ? BUTTON_VARIANT.SECONDARY : BUTTON_VARIANT.PRIMARY}
          iconLeft={passed ? ICON_NAME.REFRESH : undefined}
          iconRight={null}
          disabled={!testing && !canTest}
          onClick={testing ? onCancel : onTest}
        />
        {blockedReason && !testing && (
          <p className="nhsn-link__server-hint">
            <Icon name={ICON_NAME.INFO} size={FIELD_NOTE_ICON_SIZE} />
            {blockedReason}
          </p>
        )}
      </div>
    </Section>
  );
}
