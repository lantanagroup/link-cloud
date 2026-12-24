import {useMemo, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {Select, type SelectOption} from '../../../fields';
import {QUERY_KEYS} from '../../../shared/appConstants';
import {useLazySearchPages} from '../../../shared/useServerPaging';
import {HSLOC_PICKER_PAGE_SIZE} from './constants';

const PICKER_KEY = [QUERY_KEYS.HSLOC_CODES_PAGE, 'picker'] as const;

export interface HslocCodePickerProps {
  id: string;
  /** Already translated; hidden, it names the combobox for its row. */
  label: string;
  value: string;
  error?: string;
  onChange: (code: string) => void;
  onBlur: () => void;
}

/** A row's HSLOC code: type to search on the server; the list loads more codes as it is scrolled. */
export function HslocCodePicker({id, label, value, error, onChange, onBlur}: HslocCodePickerProps) {
  const {t} = useTranslation('onboarding');
  const [search, setSearch] = useState('');
  const api = useApiClient();
  const codes = useLazySearchPages(PICKER_KEY, request => api.getHslocCodesPage(request), search, HSLOC_PICKER_PAGE_SIZE);

  const options = useMemo<SelectOption[]>(() => {
    const matches = codes.items.map(code => ({
      value: code.code,
      label: t('mapLocationCodes.option', {
        code: code.code,
        name: code.cdcLabel ?? code.display
      })
    }));
    // The saved code may be on no page loaded yet; keep it so the field still shows it.
    return value && !matches.some(option => option.value === value) ? [{value, label: value}, ...matches] : matches;
  }, [codes.items, value, t]);

  return (
    <Select
      id={id}
      label={label}
      hideLabel
      searchable
      options={options}
      value={value}
      placeholder={t('mapLocationCodes.fields.hslocPlaceholder')}
      error={error ?? (codes.isError ? t('mapLocationCodes.codesLoadError') : undefined)}
      onSearch={setSearch}
      onScrollEnd={codes.loadMore}
      onChange={onChange}
      onBlur={onBlur}
    />
  );
}
