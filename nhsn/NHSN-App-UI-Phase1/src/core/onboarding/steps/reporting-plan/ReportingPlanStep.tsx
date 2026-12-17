import React, {useCallback, useMemo, useState} from 'react';
import {useQuery} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {ReportingPlan} from '../../../api/contracts';
import {acronymTitle, Button, HeadingPause, MessageContainer, NHSNLoadingIndicator, StepActions} from '../../../fields';
import type {StepProps} from '../../flow';
import {useOnboarding} from '../../OnboardingProvider';
import {useStableCallback, useStepChrome} from '../../StepChrome';

/** Indexed by month - 1; the plan carries the month as a number so the wording stays here. */
const MONTH_KEYS = [
  'onboarding:reportingPlan.months.january',
  'onboarding:reportingPlan.months.february',
  'onboarding:reportingPlan.months.march',
  'onboarding:reportingPlan.months.april',
  'onboarding:reportingPlan.months.may',
  'onboarding:reportingPlan.months.june',
  'onboarding:reportingPlan.months.july',
  'onboarding:reportingPlan.months.august',
  'onboarding:reportingPlan.months.september',
  'onboarding:reportingPlan.months.october',
  'onboarding:reportingPlan.months.november',
  'onboarding:reportingPlan.months.december'
];

interface ReportingPlanTableRow {
  id: string;
  monthKey: string;
  year: number;
  measures: string[];
  projected: boolean;
}

/**
 * The plan's rows as the table shows them. A row the table could not render honestly -- a month
 * outside 1-12, or no measures -- is dropped rather than shown blank.
 */
export function toTableRows(plan: ReportingPlan | undefined): ReportingPlanTableRow[] {
  return (plan?.rows ?? [])
    .filter(row => Number.isInteger(row.month) && row.month >= 1 && row.month <= 12 && row.measures?.length > 0)
    .map(row => ({
      id: `${row.year}-${String(row.month).padStart(2, '0')}`,
      monthKey: MONTH_KEYS[row.month - 1],
      year: row.year,
      measures: [...row.measures].sort((a, b) => a.localeCompare(b)),
      projected: row.projected === true
    }));
}

export function ReportingPlanStep({onNext, onBack}: StepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const {saving, savingDirection, save} = useOnboarding();

  // The facility's real plan, read from DMRP on every visit. Nothing is kept between visits
  // (gcTime: 0): the plan changes once the Facility Information save creates the facility and
  // enrolls it, so a copy from an earlier visit would show a returning user a plan that is no
  // longer theirs.
  const {
    data: plan,
    isLoading: loading,
    error: planError
  } = useQuery({
    queryKey: ['reportingPlan'],
    queryFn: () => api.getReportingPlan(),
    gcTime: 0
  });
  const rows = useMemo(() => toTableRows(plan), [plan]);
  const hasProjectedRows = rows.some(row => row.projected);

  // No editable fields means patch() never fires, so advanceTo() would skip the save that
  // enrolls the facility server-side -- force it directly instead. `continuing` keeps the Continue
  // spinner up through that save; it resets in the same tick onNext() takes over, so there's no gap.
  const [continuing, setContinuing] = useState(false);
  const handleNext = useCallback(async () => {
    setContinuing(true);
    const saved = await save();
    if (saved) {
      onNext();
    }
    setContinuing(false);
  }, [save, onNext]);

  const stableOnBack = useStableCallback(onBack);
  const stableOnNext = useStableCallback(handleNext);

  useStepChrome(
    useMemo(
      () => ({
        title: acronymTitle(<HeadingPause>{t('onboarding:reportingPlan.title')}</HeadingPause>),
        footer: (
          <StepActions saving={saving}>
            <Button variant="secondary" onClick={stableOnBack} disabled={saving} loading={savingDirection === 'back'}>
              {t('common:actions.back')}
            </Button>
            {/* Never gated on the plan: this step informs, and a new facility has no plan to show
                until Facility Information is saved. Gating here would strand it on step 2. */}
            <Button onClick={stableOnNext} disabled={saving} loading={continuing || savingDirection === 'next'}>
              {t('common:actions.continue')}
            </Button>
          </StepActions>
        )
      }),
      [t, saving, savingDirection, continuing, stableOnBack, stableOnNext]
    )
  );

  return (
    <>
      <p className="nhsn-link__subtitle">{t('onboarding:reportingPlan.subtitle')}</p>

      {loading ? (
        <NHSNLoadingIndicator />
      ) : planError ? (
        <MessageContainer type="error" showIcon>
          <span role="alert">{t('onboarding:reportingPlan.scheduleUnavailable')}</span>
        </MessageContainer>
      ) : rows.length === 0 ? (
        <MessageContainer type="info" showIcon>
          {t('onboarding:reportingPlan.noPlanOnRecord')}
        </MessageContainer>
      ) : (
        <>
          <div className="nhsn-link__reporting-plan-table-scroll" tabIndex={-1}>
            <table className="nhsn-link__reporting-plan-table">
              <caption className="nhsn-link__visually-hidden">{t('onboarding:reportingPlan.title')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('onboarding:reportingPlan.columns.month')}</th>
                  <th scope="col">{t('onboarding:reportingPlan.columns.year')}</th>
                  <th scope="col">{t('onboarding:reportingPlan.columns.measures')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map(row => (
                  <tr key={row.id}>
                    <td>
                      {t(row.monthKey)}
                      {row.projected && (
                        <span className="nhsn-link__reporting-plan-projected">
                          {t('onboarding:reportingPlan.projected')}
                        </span>
                      )}
                    </td>
                    <td>{row.year}</td>
                    <td>
                      <ul>
                        {row.measures.map(measure => (
                          <li key={measure}>{measure}</li>
                        ))}
                      </ul>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {hasProjectedRows && (
            <p className="nhsn-link__reporting-plan-note">{t('onboarding:reportingPlan.projectedNote')}</p>
          )}
        </>
      )}
    </>
  );
}

export default ReportingPlanStep;
