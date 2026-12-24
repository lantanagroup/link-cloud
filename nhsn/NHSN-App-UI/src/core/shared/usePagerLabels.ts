import {useTranslation} from 'react-i18next';
import type {PagerLabels} from '../fields';

/** The DataTable pager's text; only the navigation's name differs from table to table. */
export function usePagerLabels(ariaLabel: string): PagerLabels {
  const {t} = useTranslation('common');
  return {
    ariaLabel,
    range: (from, to, total) => t('pager.range', {from, to, total}),
    page: page => t('pager.page', {page}),
    previous: t('pager.previous'),
    next: t('pager.next')
  };
}
