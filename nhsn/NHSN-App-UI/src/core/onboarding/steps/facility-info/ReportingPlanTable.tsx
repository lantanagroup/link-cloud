import {useTranslation} from 'react-i18next';
import type {ReportingPlan} from '../../../api/contracts';
import {toPlanRows} from './reportingPlanRows';

/** The look-ahead as the design shows it: Month | Module | Measure, one row per reporting month. */
export function ReportingPlanTable({plan}: {plan: ReportingPlan}) {
  const {t} = useTranslation('onboarding');
  const rows = toPlanRows(plan.rows);

  return (
    <div className="nhsn-link__facility-plan-wrap">
      <table className="nhsn-link__facility-plan">
        <caption className="nhsn-link__visually-hidden">{t('facilityDetails.planHeading')}</caption>
        <thead>
          <tr>
            <th scope="col">{t('facilityDetails.planColumnMonth')}</th>
            <th scope="col">{t('facilityDetails.planColumnModule')}</th>
            <th scope="col">{t('facilityDetails.planColumnMeasure')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map(row => (
            <tr key={row.key}>
              <td>{`${row.month.slice(0, 3)} ${row.year}`}</td>
              <td>
                {row.measures.map(measure => (
                  <div key={measure.name}>{measure.name}</div>
                ))}
              </td>
              <td>
                {row.measures.map(measure => (
                  <div key={measure.name}>
                    {measure.typeKey
                      ? t(`facility.dmrp.types.${measure.typeKey}`)
                      : (measure.frequency ?? t('facility.dmrp.typeMissing'))}
                  </div>
                ))}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
