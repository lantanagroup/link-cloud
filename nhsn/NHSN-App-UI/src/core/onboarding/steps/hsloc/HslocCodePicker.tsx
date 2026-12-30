import {useMemo, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {TypeAhead} from '../../../fields/TypeAhead';
import {QUERY_KEYS, type Option} from '../../../shared/appConstants';
import {useDebounced} from '../../../shared/useDebounced';
import {useLazySearchPages} from '../../../shared/useServerPaging';
import {HSLOC_PICKER_PAGE_SIZE, HSLOC_QUERY_SCOPE, HSLOC_SEARCH_DEBOUNCE_MS} from './constants';

const PICKER_KEY = [QUERY_KEYS.HSLOC_CODES_PAGE, HSLOC_QUERY_SCOPE.PICKER] as const;

export interface HslocCodePickerProps {
  id: string;
  label: string;
  value: string;
  error?: string;
  onChange: (code: string) => void;
  onBlur: () => void;
}

export function HslocCodePicker({id, label, value, error, onChange, onBlur}: HslocCodePickerProps) {
  const {t} = useTranslation('onboarding');
  const [search, setSearch] = useState('');
  const [chosen, setChosen] = useState<Option | null>(null);
  const api = useApiClient();
  const term = useDebounced(search.trim(), HSLOC_SEARCH_DEBOUNCE_MS);
  const pending = search.trim() !== term;
  const codes = useLazySearchPages(PICKER_KEY, request => api.getHslocCodesPage(request), term, HSLOC_PICKER_PAGE_SIZE);

  const options = useMemo<Option[]>(
    () =>
      codes.items.map(code => ({
        value: code.code,
        label: t('mapLocationCodes.option', {
          code: code.code,
          name: code.cdcLabel ?? code.display
        })
      })),
    [codes.items, t]
  );

  const selected = useMemo<Option | null>(() => {
    if (!value) {
      return null;
    }
    const known = options.find(option => option.value === value) ?? (chosen?.value === value ? chosen : null);
    return known ?? {value, label: value};
  }, [options, chosen, value]);

  let noOptionsText = t('mapLocationCodes.noResults', {search: term});
  if (pending || codes.isLoading) {
    noOptionsText = t('mapLocationCodes.loadingCodes');
  } else if (codes.isError) {
    noOptionsText = t('mapLocationCodes.codesLoadError');
  }

  return (
    <TypeAhead
      id={id}
      label={label}
      hideLabel
      options={pending ? [] : options}
      value={selected}
      placeholder={t('mapLocationCodes.fields.hslocPlaceholder')}
      error={error ?? (codes.isError ? t('mapLocationCodes.codesLoadError') : undefined)}
      loading={pending || codes.isLoading || codes.isFetchingNextPage}
      noOptionsText={noOptionsText}
      onSearch={setSearch}
      onScrollEnd={codes.loadMore}
      onChange={option => {
        setChosen(option);
        onChange(option?.value ?? '');
      }}
      onBlur={onBlur}
    />
  );
}
