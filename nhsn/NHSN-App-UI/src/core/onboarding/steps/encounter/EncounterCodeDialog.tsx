import {useIsFetching, useQueryClient} from '@tanstack/react-query';
import {useMemo, useState} from 'react';
import type {UIEvent} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {Alert, Button, DataTable, Dialog, Select, TextField} from '../../../fields';
import type {DataTableColumn, DataTableRow} from '../../../fields';
import {ALERT_TONE, BUTTON_VARIANT, QUERY_KEYS, SELECT_SCROLL_END_THRESHOLD, TEXT_FIELD_TYPE} from '../../../shared/appConstants';
import {CODE_SEARCH, CODE_SYSTEM, systemLabel} from './encounter.constants';
import {encounterTypeValue} from './mappings';
import type {CodeSystemFilter} from './types';
import {useDebounced} from '../../../shared/useDebounced';
import {useLazySearchPages} from '../../../shared/useServerPaging';
import './EncounterCodeDialog.css';

export interface EncounterCodeDialogProps {
  open: boolean;
  onClose: () => void;
  /** The `<system>|<code>` values the mappings use, shown in bold in the list. */
  usedTargets: readonly string[];
}

const REFERENCE_KEY = [QUERY_KEYS.ENCOUNTER_CODES_PAGE, 'reference'] as const;
const ROW_KEY = 'key';
const COLUMN = {
  SYSTEM: 'system',
  CODE: 'code',
  DESCRIPTION: 'display'
} as const;

/** The design's CPT / SNOMED reference: a searchable, paged, browse-only table of the codes a local code can map to. */
export function EncounterCodeDialog({open, onClose, usedTargets}: EncounterCodeDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const [searchText, setSearchText] = useState('');
  const [system, setSystem] = useState<CodeSystemFilter>(CODE_SYSTEM.ALL);

  const debouncedSearch = useDebounced(searchText.trim(), CODE_SEARCH.DEBOUNCE_MS);
  const search = debouncedSearch.length >= CODE_SEARCH.MIN_LENGTH ? debouncedSearch : '';
  const shortSearch = searchText.trim().length > 0 && searchText.trim().length < CODE_SEARCH.MIN_LENGTH;

  const systemFilter = system === CODE_SYSTEM.ALL ? undefined : system;
  const query = useLazySearchPages(
    [...REFERENCE_KEY, systemFilter ?? ''],
    request => api.getEncounterCodesPage({...request, system: systemFilter}),
    search,
    CODE_SEARCH.REFERENCE_PAGE_SIZE
  );
  const queryClient = useQueryClient();
  const fetching = useIsFetching({queryKey: REFERENCE_KEY}) > 0;
  const loadingMore = fetching && !query.isLoading;
  const used = useMemo(() => new Set(usedTargets), [usedTargets]);

  const columns = useMemo<DataTableColumn[]>(
    () => [
      {
        key: COLUMN.SYSTEM,
        label: t('onboarding:mapEncounterCodes.reference.columns.system'),
        width: '110px'
      },
      {
        key: COLUMN.CODE,
        label: t('onboarding:mapEncounterCodes.reference.columns.code'),
        width: '130px'
      },
      {
        key: COLUMN.DESCRIPTION,
        label: t('onboarding:mapEncounterCodes.reference.columns.description')
      }
    ],
    [t]
  );

  const systemOptions = useMemo(
    () => [
      {
        value: CODE_SYSTEM.ALL,
        label: t('onboarding:mapEncounterCodes.reference.systemAll')
      },
      {value: CODE_SYSTEM.CPT, label: CODE_SYSTEM.CPT},
      {value: CODE_SYSTEM.SNOMED, label: CODE_SYSTEM.SNOMED}
    ],
    [t]
  );

  const items = query.items;
  const rows = useMemo<DataTableRow[]>(
    () =>
      items.map(item => {
        const bold = used.has(encounterTypeValue(item));
        const cell = (text: string) => (bold ? <strong>{text}</strong> : text);
        return {
          [COLUMN.SYSTEM]: cell(systemLabel(item.system)),
          [COLUMN.CODE]: cell(item.code),
          [COLUMN.DESCRIPTION]: (
            <>
              {cell(item.display)}
              {bold && <span className="nhsn-link__visually-hidden"> {t('onboarding:mapEncounterCodes.reference.used')}</span>}
            </>
          ),
          [ROW_KEY]: encounterTypeValue(item)
        };
      }),
    [items, used, t]
  );

  const onScroll = (event: UIEvent<HTMLDivElement>) => {
    const {scrollTop, clientHeight, scrollHeight} = event.currentTarget;
    if (scrollTop + clientHeight >= scrollHeight - SELECT_SCROLL_END_THRESHOLD) {
      query.loadMore();
    }
  };

  let body;
  if (query.isError) {
    body = (
      <Alert tone={ALERT_TONE.DANGER} title={t('onboarding:mapEncounterCodes.codesLoadError')}>
        <div className="nhsn-link__enc-ref-actions">
          <Button
            variant={BUTTON_VARIANT.SECONDARY}
            iconRight={null}
            label={t('onboarding:mapEncounterCodes.reference.retry')}
            onClick={() => void queryClient.resetQueries({queryKey: REFERENCE_KEY})}
          />
        </div>
      </Alert>
    );
  } else if (query.isLoading) {
    body = (
      <p className="nhsn-link__enc-ref-status" role="status">
        {t('onboarding:mapEncounterCodes.loadingCodes')}
      </p>
    );
  } else {
    body = (
      <>
        <p className="nhsn-link__enc-ref-count" role="status">
          {t('onboarding:mapEncounterCodes.reference.resultCount', {shown: items.length})}
        </p>
        <div
          className="nhsn-link__enc-ref-scroll"
          role="region"
          tabIndex={0}
          aria-label={t('onboarding:mapEncounterCodes.reference.listLabel')}
          onScroll={onScroll}
        >
          <DataTable
            columns={columns}
            rows={rows}
            getRowKey={row => String(row[ROW_KEY])}
            emptyLabel={t('onboarding:mapEncounterCodes.noResults', {search})}
          />
          {loadingMore && (
            <p className="nhsn-link__enc-ref-status" role="status">
              {t('onboarding:mapEncounterCodes.reference.loadingMore')}
            </p>
          )}
        </div>
      </>
    );
  }

  return (
    <Dialog open={open} title={t('onboarding:mapEncounterCodes.reference.title')} closeLabel={t('common:actions.close')} onClose={onClose}>
      <div className="nhsn-link__enc-ref">
        <p className="nhsn-link__enc-ref-intro">{t('onboarding:mapEncounterCodes.reference.intro')}</p>
        <div className="nhsn-link__enc-ref-filters">
          <TextField
            label={t('onboarding:mapEncounterCodes.reference.searchLabel')}
            type={TEXT_FIELD_TYPE.SEARCH}
            placeholder={t('onboarding:mapEncounterCodes.reference.searchPlaceholder')}
            hint={
              shortSearch
                ? t('onboarding:mapEncounterCodes.reference.searchHint', {
                    min: CODE_SEARCH.MIN_LENGTH
                  })
                : undefined
            }
            required={false}
            value={searchText}
            onChange={setSearchText}
          />
          <Select<CodeSystemFilter>
            label={t('onboarding:mapEncounterCodes.reference.systemLabel')}
            options={systemOptions}
            value={system}
            required={false}
            onChange={setSystem}
          />
        </div>
        {body}
      </div>
    </Dialog>
  );
}
