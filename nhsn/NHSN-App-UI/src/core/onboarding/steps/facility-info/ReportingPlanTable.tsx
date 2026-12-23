import {useTranslation} from 'react-i18next';
import type {ReportingFrequency, ReportingPlan} from '../../../api/contracts';
import {DataTable} from '../../../fields';
import type {DataTableColumn, DataTableRow} from '../../../fields';

const FREQUENCY_TYPE_KEY: Partial<Record<ReportingFrequency, string>> = {
  Daily: 'daily',
  Monthly: 'monthly'
};

export function ReportingPlanTable({plan}: {plan: ReportingPlan}) {
  const {t} = useTranslation('onboarding');

  const columns: DataTableColumn[] = [
    {key: 'month', label: t('facilityDetails.planColumnMonth')},
    {key: 'module', label: t('facilityDetails.planColumnModule')},
    {key: 'measure', label: t('facilityDetails.planColumnMeasure')}
  ];

  const measureType = (frequency: ReportingFrequency | null) => {
    if (!frequency) {
      return t('facility.dmrp.typeMissing');
    }
    const typeKey = FREQUENCY_TYPE_KEY[frequency];
    return typeKey ? t(`facility.dmrp.types.${typeKey}`) : frequency;
  };

  const rows: DataTableRow[] = plan.rows.flatMap(row => {
    const measures = row.measures.length > 0 ? row.measures : [undefined];
    return measures.map((measure, index) => ({
      month:
        index === 0 ? (
          <span className="nhsn-link__facility-plan-first">{`${row.month.slice(0, 3)} ${row.year}`}</span>
        ) : null,
      module: measure?.name,
      measure: measure ? measureType(measure.frequency) : null
    }));
  });

  return (
    <>
      <p className="nhsn-link__facility-plan-caption">{t('facility.dmrp.caption')}</p>
      <DataTable columns={columns} rows={rows} ariaLabel={t('facilityDetails.planHeading')} />
    </>
  );
}
