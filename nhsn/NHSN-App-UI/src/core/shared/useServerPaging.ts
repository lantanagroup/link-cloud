import {useDeferredValue, useMemo} from 'react';
import {keepPreviousData, useInfiniteQuery, useQuery} from '@tanstack/react-query';
import type {PageRequest, Paged} from '../api/contracts';

export type FetchSearchPage<T> = (request: PageRequest & {search?: string}) => Promise<Paged<T>>;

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

export function useLazySearchPages<T>(key: readonly unknown[], fetchPage: FetchSearchPage<T>, search: string, pageSize: number) {
  const term = useDeferredValue(search.trim());
  const query = useInfiniteQuery({
    queryKey: [...key, term, pageSize],
    queryFn: ({pageParam}) => fetchPage({page: pageParam, pageSize, search: term || undefined}),
    initialPageParam: 1,
    getNextPageParam: last => (last.page * last.pageSize < last.totalCount ? last.page + 1 : undefined),
    staleTime: Infinity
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
    loadMore
  };
}
