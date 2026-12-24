import {useCallback, useMemo, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {Alert, DataTable, Dialog, Pager, TextField, type DataTableRow} from '../../../fields';
import {useApiClient} from '../../../api/ApiClientContext';
import type {PageRequest} from '../../../api/contracts';
import {ALERT_TONE, QUERY_KEYS} from '../../../shared/appConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {
  HSLOC_MAPPED_FROM_SEPARATOR,
  HSLOC_QUERY_SCOPE,
  HSLOC_REFERENCE_CODE_WIDTH,
  HSLOC_REFERENCE_COLUMN,
  HSLOC_REFERENCE_PAGE_SIZE,
  HSLOC_REFERENCE_ROW_KEY
} from './constants';
import {useSearchPage} from '../../../shared/useServerPaging';

const REFERENCE_KEY = [QUERY_KEYS.HSLOC_CODES_PAGE, HSLOC_QUERY_SCOPE.REFERENCE] as const;

export interface HslocReferenceDialogProps {
  open: boolean;
  mappedFrom: ReadonlyMap<string, readonly string[]>;
  onClose: () => void;
}

export function HslocReferenceDialog({open, mappedFrom, onClose}: HslocReferenceDialogProps) {
  const {t} = useTranslation('onboarding');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const api = useApiClient();
  const fetchPage = (request: PageRequest & {search?: string}) => api.getHslocCodesPage(request);
  const codes = useSearchPage(REFERENCE_KEY, fetchPage, search, page, HSLOC_REFERENCE_PAGE_SIZE, open);
  const all = useSearchPage(REFERENCE_KEY, fetchPage, '', 1, HSLOC_REFERENCE_PAGE_SIZE, open);
  const pagerLabels = usePagerLabels(t('mapLocationCodes.reference.pagesLabel'));
  const getRowKey = useCallback((row: DataTableRow) => String(row[HSLOC_REFERENCE_ROW_KEY]), []);

  const rows = useMemo<DataTableRow[]>(
    () =>
      (codes.data?.items ?? []).map(code => {
        const sources = mappedFrom.get(code.code) ?? [];
        const cell = (text: string) => (sources.length > 0 ? <strong>{text}</strong> : text);
        return {
          [HSLOC_REFERENCE_ROW_KEY]: code.code,
          [HSLOC_REFERENCE_COLUMN.CODE]: cell(code.code),
          [HSLOC_REFERENCE_COLUMN.DESCRIPTION]: cell(code.display),
          [HSLOC_REFERENCE_COLUMN.CDC_LABEL]: cell(code.cdcLabel ?? ''),
          [HSLOC_REFERENCE_COLUMN.MAPPED_FROM]: cell(sources.join(HSLOC_MAPPED_FROM_SEPARATOR))
        };
      }),
    [codes.data, mappedFrom]
  );

  const changeSearch = (value: string) => {
    setSearch(value);
    setPage(1);
  };

  const close = () => {
    changeSearch('');
    onClose();
  };

  const totalCount = codes.data?.totalCount ?? 0;
  const pager =
    !codes.isError && totalCount > HSLOC_REFERENCE_PAGE_SIZE ? (
      <Pager page={page} pageSize={HSLOC_REFERENCE_PAGE_SIZE} totalCount={totalCount} onPageChange={setPage} labels={pagerLabels} />
    ) : undefined;

  return (
    <Dialog
      open={open}
      title={t('mapLocationCodes.reference.title')}
      closeLabel={t('mapLocationCodes.reference.close')}
      footer={pager}
      onClose={close}>
      <div className="nhsn-link__hsloc-reference-search">
        <TextField
          label={t('mapLocationCodes.reference.search')}
          placeholder={t('mapLocationCodes.reference.searchPlaceholder')}
          required={false}
          value={search}
          onChange={changeSearch}
        />
        {!codes.isError && (
          <p className="nhsn-link__hsloc-reference-count" role="status">
            {!codes.data
              ? t('mapLocationCodes.reference.loading')
              : search.trim()
                ? t('mapLocationCodes.reference.count', {
                    count: codes.data.totalCount,
                    total: all.data?.totalCount ?? codes.data.totalCount
                  })
                : t('mapLocationCodes.reference.countAll', {total: codes.data.totalCount})}
          </p>
        )}
      </div>
      {codes.isError ? (
        <Alert tone={ALERT_TONE.DANGER} title={t('mapLocationCodes.reference.loadFailed')} />
      ) : (
        <div className="nhsn-link__hsloc-reference-table">
          <DataTable
            columns={[
              {
                key: HSLOC_REFERENCE_COLUMN.CODE,
                label: t('mapLocationCodes.reference.code'),
                width: HSLOC_REFERENCE_CODE_WIDTH
              },
              {
                key: HSLOC_REFERENCE_COLUMN.DESCRIPTION,
                label: t('mapLocationCodes.reference.description')
              },
              {
                key: HSLOC_REFERENCE_COLUMN.CDC_LABEL,
                label: t('mapLocationCodes.reference.cdcLabel')
              },
              {
                key: HSLOC_REFERENCE_COLUMN.MAPPED_FROM,
                label: t('mapLocationCodes.reference.mappedFrom')
              }
            ]}
            rows={rows}
            getRowKey={getRowKey}
            emptyLabel={t('mapLocationCodes.reference.empty')}
          />
        </div>
      )}
    </Dialog>
  );
}
