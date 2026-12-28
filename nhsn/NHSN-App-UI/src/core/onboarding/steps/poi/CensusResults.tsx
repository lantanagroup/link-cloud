import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useQueryClient} from '@tanstack/react-query';
import {useApiClient} from '../../../api/ApiClientContext';
import type {CensusListKey, CensusPatient, Paged} from '../../../api/contracts';
import {Tabs, TextField, type DataTableSort} from '../../../fields';
import {QUERY_KEYS} from '../../../shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {useSearchPage} from '../../../shared/useServerPaging';
import {CensusDownloadButton} from './CensusDownloadButton';
import {PatientTable} from './PatientTable';
import {POI_DEFAULT_SORT, POI_RESULTS_PAGE_SIZE, POI_SORT_BY} from './constants';
import type {PullOutcome} from './censusPull';

export interface CensusResultsProps {
  pulledOn: string;
  counts: PullOutcome['counts'];
  listIds: Partial<Record<CensusListKey, string>>;
}

interface ResultsView {
  page: number;
  search: string;
  sort: DataTableSort;
}

const FIRST_VIEW: ResultsView = {page: 1, search: '', sort: POI_DEFAULT_SORT};

const listKeyPrefix = (pulledOn: string, listKey: CensusListKey) => [QUERY_KEYS.CENSUS_PATIENTS, pulledOn, listKey] as const;

const resultsKey = (pulledOn: string, listKey: CensusListKey, sort: DataTableSort) =>
  [...listKeyPrefix(pulledOn, listKey), sort.key, sort.descending] as const;

const SEARCH_TERM_INDEX = resultsKey('', CENSUS_LIST_KEYS[0], POI_DEFAULT_SORT).length;

/** The six located lists as tabs, each showing its patients one page at a time. */
export function CensusResults({pulledOn, counts, listIds}: CensusResultsProps) {
  const {t} = useTranslation('onboarding');
  const client = useApiClient();
  const queryClient = useQueryClient();
  const [active, setActive] = useState<CensusListKey>(CENSUS_LIST_KEYS[0]);
  const [view, setView] = useState<ResultsView>(FIRST_VIEW);
  const pagerLabels = usePagerLabels(t('poi.results.pagesLabel'));
  const result = useSearchPage(
    resultsKey(pulledOn, active, view.sort),
    request =>
      client.getPatientListPage(active, {
        ...request,
        sortBy: POI_SORT_BY[view.sort.key as keyof typeof POI_SORT_BY],
        descending: view.sort.descending
      }),
    view.search,
    view.page,
    POI_RESULTS_PAGE_SIZE
  );

  const knownCount = (key: CensusListKey): number | undefined =>
    counts?.[key] ??
    queryClient
      .getQueriesData<Paged<CensusPatient>>({queryKey: listKeyPrefix(pulledOn, key), predicate: query => query.queryKey[SEARCH_TERM_INDEX] === ''})
      .find(([, data]) => data)?.[1]?.totalCount;

  const total = knownCount(active);
  const tabs = CENSUS_LIST_KEYS.map(key => ({id: key, label: t(`poi.results.tabs.${key}`), count: knownCount(key)}));

  const changeTab = (key: CensusListKey) => {
    setActive(key);
    setView(FIRST_VIEW);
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
        <div className="nhsn-link__poi-results-tools">
          <TextField
            label={t('poi.results.filter')}
            hideLabel
            placeholder={t('poi.results.filter')}
            required={false}
            value={view.search}
            onChange={search => setView(current => ({...current, search, page: 1}))}
          />
          <CensusDownloadButton listKey={active} />
        </div>
        <PatientTable
          result={result}
          filtered={view.search.trim() !== ''}
          page={view.page}
          onPageChange={page => setView(current => ({...current, page}))}
          pagerLabels={pagerLabels}
          sort={view.sort}
          onSortChange={sort => setView(current => ({...current, sort, page: 1}))}
        />
      </div>
    </Tabs>
  );
}
