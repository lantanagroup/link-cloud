import {useTranslation} from 'react-i18next';
import type {UseQueryResult} from '@tanstack/react-query';
import type {CensusPatient, Paged} from '../../../api/contracts';
import {Alert, DataTable, Icon, type DataTableRow, type DataTableSort, type PagerLabels} from '../../../fields';
import {ALERT_TONE, FIELD_NOTE_ICON_SIZE, ICON_NAME} from '../../../shared/appConstants';
import {POI_RESULT_COLUMN, POI_RESULTS_PAGE_SIZE} from './constants';

export interface PatientTableProps {
  result: UseQueryResult<Paged<CensusPatient>>;
  filtered: boolean;
  page: number;
  onPageChange: (page: number) => void;
  pagerLabels: PagerLabels;
  sort: DataTableSort;
  onSortChange: (sort: DataTableSort) => void;
}

const getRowKey = (row: DataTableRow) => String(row[POI_RESULT_COLUMN.ID]);

const toRow = ({id, lastName, firstName}: CensusPatient): DataTableRow => ({
  [POI_RESULT_COLUMN.ID]: id,
  [POI_RESULT_COLUMN.LAST_NAME]: lastName ?? '',
  [POI_RESULT_COLUMN.FIRST_NAME]: firstName ?? ''
});

/** One page of one list's patients, or the reason there are none to show. */
export function PatientTable({result, filtered, page, onPageChange, pagerLabels, sort, onSortChange}: PatientTableProps) {
  const {t} = useTranslation('onboarding');

  if (result.isError) {
    return <Alert tone={ALERT_TONE.DANGER} title={t('poi.results.loadFailed')} body={t('poi.results.loadFailedBody')} />;
  }
  if (result.isPending) {
    return (
      <p className="nhsn-link__task-hint" role="status">
        <span className="nhsn-link__ds-spin">
          <Icon name={ICON_NAME.LOADER} size={FIELD_NOTE_ICON_SIZE} />
        </span>
        {t('poi.results.loading')}
      </p>
    );
  }
  if (result.data.totalCount === 0 && !filtered) {
    return <Alert tone={ALERT_TONE.WARNING} title={t('poi.results.emptyList')} body={t('poi.results.emptyListBody')} />;
  }
  return (
    <div className="nhsn-link__poi-patients">
    <DataTable
      columns={[
        {key: POI_RESULT_COLUMN.ID, label: t('poi.results.columns.id'), sortable: true},
        {key: POI_RESULT_COLUMN.LAST_NAME, label: t('poi.results.columns.lastName'), sortable: true},
        {key: POI_RESULT_COLUMN.FIRST_NAME, label: t('poi.results.columns.firstName'), sortable: true}
      ]}
      rows={result.data.items.map(toRow)}
      getRowKey={getRowKey}
      emptyLabel={t('poi.results.noMatch')}
      sort={sort}
      onSortChange={onSortChange}
      paging={{page, pageSize: POI_RESULTS_PAGE_SIZE, totalCount: result.data.totalCount, onPageChange, labels: pagerLabels}}
    />
    </div>
  );
}
