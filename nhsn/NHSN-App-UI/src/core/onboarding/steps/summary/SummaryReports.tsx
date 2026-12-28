import {forwardRef} from 'react';
import {useTranslation} from 'react-i18next';
import type {ReportDetail} from '../../../api/contracts';
import {Alert, Button, Chip, DataTable, type DataTableRow} from '../../../fields';
import {ALERT_TONE, BUTTON_SIZE, BUTTON_VARIANT, ICON_NAME} from '../../../shared/appConstants';
import {REPORT_COLUMNS, REPORT_STATUS_CHIP, REPORT_STATUS_KEY, SUMMARY_LIST_SEPARATOR, SUMMARY_ROW_KEY} from './constants';
import {newestFirst} from './sections';
import {SummaryCard} from './SummaryCard';
import {NotSet} from './SummaryFields';

export interface SummaryReportsProps {
  overline: string;
  reports: readonly ReportDetail[] | undefined;
  failed: boolean;
  onRetry: () => void;
  onOpenStatus: () => void;
}

export const SummaryReports = forwardRef<HTMLElement, SummaryReportsProps>(function SummaryReports(
  {overline, reports, failed, onRetry, onOpenStatus},
  ref
) {
  const {t} = useTranslation('onboarding');
  const sorted = newestFirst(reports ?? []);
  const latest = sorted[0]?.reportId;

  const rows = sorted.map(
    (report): DataTableRow => ({
      [SUMMARY_ROW_KEY]: report.reportId,
      report: report.reportId === latest ? t('configSummary.reports.latest', {report: report.reportId}) : report.reportId,
      created: t('configSummary.reports.created', {date: new Date(report.createDate)}),
      measures: report.measures.join(SUMMARY_LIST_SEPARATOR),
      dateRange: t('configSummary.reports.range', {start: new Date(report.startDate), end: new Date(report.endDate)}),
      patients: String(report.patientCount),
      status: <Chip label={t(REPORT_STATUS_KEY[report.status])} status={REPORT_STATUS_CHIP[report.status]} />
    })
  );

  const body = () => {
    if (failed) {
      return (
        <Alert tone={ALERT_TONE.DANGER} title={t('configSummary.reports.loadFailed')}>
          <Button variant={BUTTON_VARIANT.SECONDARY} iconRight={null} label={t('configSummary.retry')} onClick={onRetry} />
        </Alert>
      );
    }
    if (!rows.length) {
      return (
        <p className="nhsn-link__summary-empty">
          <NotSet label={t('configSummary.reports.empty')} />
        </p>
      );
    }
    return (
      <DataTable
        columns={REPORT_COLUMNS.map(key => ({key, label: t(`configSummary.reports.columns.${key}`)}))}
        rows={rows}
        getRowKey={row => String(row[SUMMARY_ROW_KEY])}
        emptyLabel={t('configSummary.reports.empty')}
      />
    );
  };

  return (
    <SummaryCard
      ref={ref}
      overline={overline}
      title={t('configSummary.reports.title')}
      action={
        rows.length > 0 && (
          <Button
            variant={BUTTON_VARIANT.SECONDARY}
            size={BUTTON_SIZE.SM}
            iconRight={ICON_NAME.ARROW_RIGHT}
            label={t('configSummary.reports.open')}
            onClick={onOpenStatus}
          />
        )
      }>
      {body()}
    </SummaryCard>
  );
});
