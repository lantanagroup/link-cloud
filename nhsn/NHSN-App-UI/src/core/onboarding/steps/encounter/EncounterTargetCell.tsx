import {useMemo, useState} from 'react';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import {TypeAhead} from '../../../fields';
import {QUERY_KEYS} from '../../../shared/appConstants';
import type {Option} from '../../../shared/appConstants';
import {CODE_SEARCH, systemLabel} from './encounter.constants';
import {encounterTypeValue, parseTarget} from './mappings';
import type {TargetCellProps} from './types';
import {useDebounced} from '../../../shared/useDebounced';
import {useLazySearchPages} from '../../../shared/useServerPaging';

/** The CPT or SNOMED cell: a typeahead that searches the reference codes on the server once three characters are typed, and loads the next page when its list is scrolled to the end. */
export function EncounterTargetCell({label, value, display, error, onSelect, onClear, onBlur, popupContainer}: TargetCellProps) {
  const {t} = useTranslation('onboarding');
  const api = useApiClient();
  const [text, setText] = useState('');
  const typed = useDebounced(text.trim(), CODE_SEARCH.DEBOUNCE_MS);
  const search = Math.min(text.trim().length, typed.length) >= CODE_SEARCH.MIN_LENGTH ? typed : undefined;

  const {items, isError, isLoading, isFetchingNextPage, loadMore} = useLazySearchPages(
    [QUERY_KEYS.ENCOUNTER_CODES_PAGE],
    page => api.getEncounterCodesPage(page),
    search ?? '',
    CODE_SEARCH.PAGE_SIZE,
    search !== undefined
  );

  const options = useMemo<Option[]>(
    () =>
      items.map(code => ({
        value: encounterTypeValue(code),
        label: t('mapEncounterCodes.option', {system: systemLabel(code.system), code: code.code, name: code.display})
      })),
    [items, t]
  );

  const selected = useMemo<Option | null>(() => {
    const target = parseTarget(value);
    if (!target) {
      return null;
    }
    const shown = {system: systemLabel(target.system), code: target.code};
    return {
      value,
      label: display ? t('mapEncounterCodes.option', {...shown, name: display}) : t('mapEncounterCodes.targetSelected', shown)
    };
  }, [value, display, t]);

  let noOptionsText = t('mapEncounterCodes.reference.searchHint', {min: CODE_SEARCH.MIN_LENGTH});
  if (text.trim().length >= CODE_SEARCH.MIN_LENGTH) {
    noOptionsText = t('mapEncounterCodes.loadingCodes');
    if (search !== undefined && !isLoading) {
      noOptionsText = isError ? t('mapEncounterCodes.codesLoadError') : t('mapEncounterCodes.noResults', {search});
    }
  }

  return (
    <TypeAhead
      hideLabel
      label={label}
      options={options}
      value={selected}
      placeholder={t('mapEncounterCodes.fields.targetPlaceholder')}
      error={error}
      loading={search !== undefined && (isLoading || isFetchingNextPage)}
      noOptionsText={noOptionsText}
      onSearch={setText}
      onScrollEnd={loadMore}
      onBlur={onBlur}
      popupContainer={popupContainer}
      onChange={chosen => {
        if (!chosen) {
          onClear();
          return;
        }
        const code = items.find(item => encounterTypeValue(item) === chosen.value);
        if (code) {
          onSelect(code);
        }
      }}
    />
  );
}
