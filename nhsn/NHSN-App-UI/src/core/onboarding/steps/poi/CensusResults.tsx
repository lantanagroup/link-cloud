import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useQueryClient} from '@tanstack/react-query';
import {useApiClient} from '../../../api/ApiClientContext';
import type {CensusListKey, CensusPatient, Paged} from '../../../api/contracts';
import {Alert, DataTable, Icon, Tabs, type DataTableRow} from '../../../fields';
import {ALERT_TONE, FIELD_NOTE_ICON_SIZE, ICON_NAME, QUERY_KEYS} from '../../../shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {useSearchPage} from '../../../shared/useServerPaging';
import {POI_RESULT_COLUMN, POI_RESULTS_PAGE_SIZE} from './constants';
import type {PullOutcome} from './censusPull';

export interface CensusResultsProps {
  pulledOn: string;
  counts: PullOutcome['counts'];
  listIds: Partial<Record<CensusListKey, string>>;
}

const getRowKey = (row: DataTableRow) => String(row[POI_RESULT_COLUMN.ID]);

const resultsKey = (pulledOn: string, listKey: CensusListKey) => [QUERY_KEYS.CENSUS_PATIENTS, pulledOn, listKey] as const;

const toRow = ({id, lastName, firstName}: CensusPatient): DataTableRow => ({
  [POI_RESULT_COLUMN.ID]: id,
  [POI_RESULT_COLUMN.LAST_NAME]: lastName ?? '',
  [POI_RESULT_COLUMN.FIRST_NAME]: firstName ?? ''
});

/** The six located lists as tabs, each showing its patients one page at a time. */
export function CensusResults({pulledOn, counts, listIds}: CensusResultsProps) {
  const {t} = useTranslation('onboarding');
  const client = useApiClient();
  const queryClient = useQueryClient();
  const [active, setActive] = useState<CensusListKey>(CENSUS_LIST_KEYS[0]);
  const [page, setPage] = useState(1);
  const pagerLabels = usePagerLabels(t('poi.results.pagesLabel'));
  const result = useSearchPage(
    resultsKey(pulledOn, active),
    request => client.getPatientListPage(active, request),
    '',
    page,
    POI_RESULTS_PAGE_SIZE
  );

  const knownCount = (key: CensusListKey): number | undefined =>
    counts?.[key] ??
    queryClient
      .getQueriesData<Paged<CensusPatient>>({queryKey: resultsKey(pulledOn, key)})
      .find(([, data]) => data)?.[1]?.totalCount;

  const total = knownCount(active);
  const tabs = CENSUS_LIST_KEYS.map(key => ({id: key, label: t(`poi.results.tabs.${key}`), count: knownCount(key)}));

  const changeTab = (key: CensusListKey) => {
    setActive(key);
    setPage(1);
  };

  const body = () => {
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
    if (result.data.totalCount === 0) {
      return <Alert tone={ALERT_TONE.WARNING} title={t('poi.results.emptyList')} body={t('poi.results.emptyListBody')} />;
    }
    return (
      <DataTable
        columns={[
          {key: POI_RESULT_COLUMN.ID, label: t('poi.results.columns.id')},
          {key: POI_RESULT_COLUMN.LAST_NAME, label: t('poi.results.columns.lastName')},
          {key: POI_RESULT_COLUMN.FIRST_NAME, label: t('poi.results.columns.firstName')}
        ]}
        rows={result.data.items.map(toRow)}
        getRowKey={getRowKey}
        emptyLabel={t('poi.results.emptyList')}
        paging={
          result.data.totalCount > POI_RESULTS_PAGE_SIZE
            ? {page, pageSize: POI_RESULTS_PAGE_SIZE, totalCount: result.data.totalCount, onPageChange: setPage, labels: pagerLabels}
            : undefined
        }
      />
    );
  };

  return (
    <Tabs ariaLabel={t('poi.results.tabsLabel')} tabs={tabs} activeTab={active} onTabChange={changeTab}>
      <div className="nhsn-link__poi-results-panel">
        <h3 className="nhsn-link__poi-results-heading">{t(`poi.lists.labels.${active}`)}</h3>
        <p className="nhsn-link__task-hint">
          {total === undefined
            ? t('poi.results.listLineNoCount', {id: listIds[active] ?? ''})
            : t('poi.results.listLine', {id: listIds[active] ?? '', count: total})}
        </p>
        {body()}
      </div>
    </Tabs>
  );
}
