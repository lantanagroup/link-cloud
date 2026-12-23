import {useId} from 'react';
import {useTranslation} from 'react-i18next';
import type {EhrVendor} from '../../../api/contracts';
import {Alert, Button, NHSNLoadingIndicator, RadioGroup, Toast} from '../../../fields';
import {ALERT_TONE, ICON_NAME, RADIO_GROUP_VARIANT, TASK_KEY, TOAST_TONE} from '../../../shared/appConstants';
import {useOpenTask} from '../../useOpenTask';
import {useSelectVendor} from '../../useSelectVendor';

export interface DashboardEhrGateProps {
  vendor?: EhrVendor;
}

export function DashboardEhrGate({vendor}: DashboardEhrGateProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const headingId = useId();
  const bodyId = useId();
  const {profiles, select} = useSelectVendor();
  const openTask = useOpenTask();
  const saving = select.isPending ? select.variables : undefined;

  const picker = () => {
    if (profiles.isError) {
      return <Alert tone={ALERT_TONE.DANGER} title={t('ehrModal.loadFailed')} />;
    }
    if (!profiles.data) {
      return (
        <div aria-busy="true">
          <NHSNLoadingIndicator />
          <p className="nhsn-link__visually-hidden" role="status">
            {t('ehrModal.loading')}
          </p>
        </div>
      );
    }
    return (
      <RadioGroup
        legend={t('ehrModal.optionsLegend')}
        legendHidden
        variant={RADIO_GROUP_VARIANT.CARDS}
        value={saving ?? vendor ?? null}
        disabled={select.isPending}
        options={profiles.data.map(profile => ({value: profile.vendor, label: profile.displayName, icon: ICON_NAME.DATABASE}))}
        onChange={value => {
          const picked = profiles.data.find(profile => profile.vendor === value);
          if (picked && picked.vendor !== vendor) {
            select.mutate(picked.vendor);
          }
        }}
      />
    );
  };

  return (
    <section className="nhsn-link__dashboard-gate" aria-labelledby={headingId}>
      <div className="nhsn-link__dashboard-gate-text">
        <p className="nhsn-link__dashboard-gate-overline">{t('dashboard.gate.overline')}</p>
        <h2 id={headingId} className="nhsn-link__dashboard-gate-title">
          {t('dashboard.gate.title')}
        </h2>
        <p id={bodyId} className="nhsn-link__dashboard-gate-body">
          {t('dashboard.gate.body')}
        </p>
      </div>
      <div className="nhsn-link__dashboard-gate-picker">{picker()}</div>
      <Button
        iconLeft={ICON_NAME.ARROW_RIGHT}
        iconRight={null}
        label={t('dashboard.gate.start')}
        disabled={!vendor || select.isPending}
        ariaDescribedBy={vendor ? undefined : bodyId}
        onClick={() => openTask(TASK_KEY.FACILITY)}
      />
      {saving && (
        <div className="nhsn-link__dashboard-gate-status">
          <Toast tone={TOAST_TONE.SAVING} message={t('dashboard.gate.saving', {ehr: saving})} announce={false} />
        </div>
      )}
      <p className="nhsn-link__visually-hidden" role="status">
        {saving ? t('dashboard.gate.saving', {ehr: saving}) : ''}
      </p>
    </section>
  );
}
