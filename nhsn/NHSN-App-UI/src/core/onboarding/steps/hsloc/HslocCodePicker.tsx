import {useMemo, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {Select, type SelectOption} from '../../../fields';
import {QUERY_KEYS} from '../../../shared/appConstants';
import {useLazySearchPages} from '../../../shared/useServerPaging';
import {HSLOC_PICKER_PAGE_SIZE, HSLOC_QUERY_SCOPE} from './constants';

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
