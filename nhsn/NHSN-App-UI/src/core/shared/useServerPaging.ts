import {useDeferredValue, useMemo} from 'react';
import {keepPreviousData, useInfiniteQuery, useQuery} from '@tanstack/react-query';
import type {PageRequest, Paged} from '../api/contracts';

/** A reference endpoint that returns one page of matches for an optional search text. */
export type FetchSearchPage<T> = (request: PageRequest & {search?: string}) => Promise<Paged<T>>;

/**
 * One server page of a searchable reference list, for a table with the DataTable pager. The search
 * text is deferred so typing does not send a request per keystroke, and the last page stays on
 * screen while the next one loads. `key` names the list, for example `[QUERY_KEYS.HSLOC_CODES_PAGE]`.
 */
export function useSearchPage<T>(
  key: readonly unknown[],
  fetchPage: FetchSearchPage<T>,
  search: string,
  page: number,
  pageSize: number,
  enabled = true
) {
  const term = useDeferredValue(search.trim());

  return useQuery({
    queryKey: [...key, term, page, pageSize],
    queryFn: () => fetchPage({page, pageSize, search: term || undefined}),
    placeholderData: keepPreviousData,
    staleTime: Infinity,
    enabled
  });
}

/**
 * A searchable reference list loaded a server page at a time, for a Select's lazy-loaded options:
 * the first page on mount, the next when `loadMore` is called (pass it as the Select's `onScrollEnd`).
 * Callers with the same key and search share one cache entry, so a table of pickers sends one
 * request per page. `items` is every loaded page, in order. While `enabled` is false nothing is sent.
 */
export function useLazySearchPages<T>(
  key: readonly unknown[],
  fetchPage: FetchSearchPage<T>,
  search: string,
  pageSize: number,
  enabled = true
) {
  const term = useDeferredValue(search.trim());
  // Deferred with the term: a caller that enables the list as the term changes must not fetch the old one.
  const termReady = useDeferredValue(enabled);
  const query = useInfiniteQuery({
    queryKey: [...key, term, pageSize],
    queryFn: ({pageParam}) => fetchPage({page: pageParam, pageSize, search: term || undefined}),
    initialPageParam: 1,
    getNextPageParam: last => (last.page * last.pageSize < last.totalCount ? last.page + 1 : undefined),
    staleTime: Infinity,
    enabled: enabled && termReady
  });

  const items = useMemo(() => query.data?.pages.flatMap(page => page.items) ?? [], [query.data]);

  const loadMore = () => {
    if (query.hasNextPage && !query.isFetchingNextPage) {
      void query.fetchNextPage();
    }
  };

  return {
    items,
    isError: query.isError,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    isFetchingNextPage: query.isFetchingNextPage,
    loadMore
  };
}
