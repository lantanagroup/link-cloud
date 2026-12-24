import {useEffect, useId, useState} from 'react';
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
  const [picked, setPicked] = useState<EhrVendor | undefined>(vendor);
  const [starting, setStarting] = useState(false);

  useEffect(() => {
    if (starting && vendor && vendor === picked) {
      setStarting(false);
      openTask(TASK_KEY.FACILITY);
    }
  }, [starting, vendor, picked, openTask]);

  const start = () => {
    if (!picked) {
      return;
    }
    if (picked === vendor) {
      openTask(TASK_KEY.FACILITY);
      return;
    }
    setStarting(true);
    select.mutate(picked, {onError: () => setStarting(false)});
  };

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
        value={saving ?? picked ?? null}
        disabled={select.isPending}
        options={profiles.data.map(profile => ({value: profile.vendor, label: profile.displayName, icon: ICON_NAME.DATABASE}))}
        onChange={value => setPicked(profiles.data.find(profile => profile.vendor === value)?.vendor)}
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
        disabled={!picked || starting}
        ariaDescribedBy={picked ? undefined : bodyId}
        onClick={start}
      />
      {saving && (
        <div className="nhsn-link__toast-stack nhsn-link__toast-stack--fixed">
          <div className="nhsn-link__toast-stack-item">
            <Toast tone={TOAST_TONE.SAVING} message={t('dashboard.gate.saving', {ehr: saving})} announce={false} />
          </div>
        </div>
      )}
      <p className="nhsn-link__visually-hidden" role="status">
        {saving ? t('dashboard.gate.saving', {ehr: saving}) : ''}
      </p>
    </section>
  );
}
