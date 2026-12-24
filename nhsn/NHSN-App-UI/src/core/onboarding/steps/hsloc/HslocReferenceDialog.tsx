import {useCallback, useMemo, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {Alert, DataTable, Dialog, Pager, TextField, type DataTableRow} from '../../../fields';
import {useApiClient} from '../../../api/ApiClientContext';
import type {PageRequest} from '../../../api/contracts';
import {ALERT_TONE, QUERY_KEYS} from '../../../shared/appConstants';
import {usePagerLabels} from '../../../shared/usePagerLabels';
import {HSLOC_REFERENCE_PAGE_SIZE} from './constants';
import {useSearchPage} from '../../../shared/useServerPaging';

const REFERENCE_KEY = [QUERY_KEYS.HSLOC_CODES_PAGE, 'reference'] as const;

const REFERENCE_COLUMN = {CODE: 'code', TYPE: 'type'} as const;

/** The row's plain code, since the CODE cell may hold markup. */
const ROW_KEY = 'codeKey';

export interface HslocReferenceDialogProps {
  open: boolean;
  /** Codes already chosen in a mapping; shown bold, as in the design. */
  usedCodes: ReadonlySet<string>;
  onClose: () => void;
}

/** The HSLOC Reference Table: search the whole vocabulary, a server page at a time. */
export function HslocReferenceDialog({open, usedCodes, onClose}: HslocReferenceDialogProps) {
  const {t} = useTranslation('onboarding');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const api = useApiClient();
  const fetchPage = (request: PageRequest & {search?: string}) => api.getHslocCodesPage(request);
  const codes = useSearchPage(REFERENCE_KEY, fetchPage, search, page, HSLOC_REFERENCE_PAGE_SIZE, open);
  // The whole vocabulary's size, for "4 of 112 HSLOC codes"; the same request as an unsearched first page.
  const all = useSearchPage(REFERENCE_KEY, fetchPage, '', 1, HSLOC_REFERENCE_PAGE_SIZE, open);
  const pagerLabels = usePagerLabels(t('mapLocationCodes.reference.pagesLabel'));
  const getRowKey = useCallback((row: DataTableRow) => String(row[ROW_KEY]), []);

  const rows = useMemo<DataTableRow[]>(
    () =>
      (codes.data?.items ?? []).map(code => {
        const label = code.cdcLabel ?? code.display;
        const used = usedCodes.has(code.code);
        return {
          [ROW_KEY]: code.code,
          [REFERENCE_COLUMN.CODE]: used ? <strong>{code.code}</strong> : code.code,
          [REFERENCE_COLUMN.TYPE]: used ? <strong>{label}</strong> : label
        };
      }),
    [codes.data, usedCodes]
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
  // In the Dialog's footer, so the pager stays in view while the codes scroll; hidden when one page holds them all.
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
      {/* Pinned above the table, so the search and the count stay in view while the codes scroll. */}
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
            {codes.data
              ? t('mapLocationCodes.reference.count', {
                  count: codes.data.totalCount,
                  total: all.data?.totalCount ?? codes.data.totalCount
                })
              : t('mapLocationCodes.reference.loading')}
          </p>
        )}
      </div>
      {codes.isError ? (
        <Alert tone={ALERT_TONE.DANGER} title={t('mapLocationCodes.reference.loadFailed')} />
      ) : (
        <DataTable
          columns={[
            {
              key: REFERENCE_COLUMN.CODE,
              label: t('mapLocationCodes.reference.code'),
              width: '120px'
            },
            {
              key: REFERENCE_COLUMN.TYPE,
              label: t('mapLocationCodes.reference.type')
            }
          ]}
          rows={rows}
          getRowKey={getRowKey}
          emptyLabel={t('mapLocationCodes.reference.empty')}
        />
      )}
    </Dialog>
  );
}
