import {useTranslation} from 'react-i18next';
import {Alert, Button, Icon, Section, Tooltip} from '../../../fields';
import {ALERT_TONE, FIELD_NOTE_ICON_SIZE, ICON_NAME, BUTTON_VARIANT} from '../../../shared/appConstants';
import type {ConnectionTestSectionProps} from './types';
import {INVALID_BASE_URL_MESSAGE_KEY, TESTED_AT_ENGLISH_LOCALE, TESTED_AT_FORMAT} from './constants';

export function ConnectionTestSection({
  outcome,
  recheck,
  tested,
  testing,
  cancelled,
  canTest,
  blockedReason,
  onTest,
  onCancel
}: ConnectionTestSectionProps) {
  const {t, i18n} = useTranslation('onboarding');
  const showResult = !testing && !cancelled;
  const passed = showResult && outcome?.success === true;
  const testedAtLocale = i18n.language.startsWith('en') ? TESTED_AT_ENGLISH_LOCALE : i18n.language;

  return (
    <Section
      title={t('server.test.title')}
      description={t('server.test.body')}
      info={<Tooltip label={t('server.moreAbout', {field: t('server.test.title')})} text={t('server.test.info')} />}>
      {passed && (
        <Alert
          tone={ALERT_TONE.SUCCESS}
          title={t('server.test.success')}
          body={t('server.test.testedAt', {time: new Intl.DateTimeFormat(testedAtLocale, TESTED_AT_FORMAT).format(new Date(outcome.testedOn))})}
        />
      )}
      {showResult && recheck && <Alert tone={ALERT_TONE.WARNING} title={t(`server.test.recheck.${recheck}`)} body={t('server.test.recheckBody')} />}
      {showResult && outcome && !outcome.success && (
        <Alert
          tone={ALERT_TONE.DANGER}
          title={outcome.requestFailed ? t('server.test.requestFailed') : t('server.test.failed')}
          body={outcome.requestFailed ? undefined : t(outcome.messageKey === INVALID_BASE_URL_MESSAGE_KEY ? 'server.test.invalidUrl' : 'server.test.troubleshootBody')}
        />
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
