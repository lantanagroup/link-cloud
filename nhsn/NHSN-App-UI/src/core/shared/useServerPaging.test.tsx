import type {ReactNode} from 'react';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {act, renderHook, waitFor} from '@testing-library/react';
import {describe, expect, it, vi} from 'vitest';
import type {PageRequest, Paged} from '../api/contracts';
import {useLazySearchPages, useSearchPage} from './useServerPaging';

const CODES = Array.from({length: 120}, (_, index) => `C${index + 1}`);

function fetchPage({page, pageSize, search}: PageRequest & {search?: string}): Promise<Paged<string>> {
  const matches = search ? CODES.filter(code => code.includes(search)) : CODES;
  return Promise.resolve({items: matches.slice((page - 1) * pageSize, page * pageSize), page, pageSize, totalCount: matches.length});
}

function wrapper({children}: {children: ReactNode}) {
  return <QueryClientProvider client={new QueryClient({defaultOptions: {queries: {retry: false}}})}>{children}</QueryClientProvider>;
}

describe('useSearchPage', () => {
  it('asks for the given page and search', async () => {
    const fetch = vi.fn(fetchPage);
    const {result} = renderHook(() => useSearchPage(['codes'], fetch, 'C1', 2, 10), {wrapper});

    await waitFor(() => expect(result.current.data?.page).toBe(2));
    expect(fetch).toHaveBeenLastCalledWith({page: 2, pageSize: 10, search: 'C1'});
  });

  it('sends nothing while disabled', () => {
    const fetch = vi.fn(fetchPage);
    renderHook(() => useSearchPage(['codes'], fetch, '', 1, 10, false), {wrapper});

    expect(fetch).not.toHaveBeenCalled();
  });
});

describe('useLazySearchPages', () => {
  it('loads one page, then appends the next on loadMore until none is left', async () => {
    const fetch = vi.fn(fetchPage);
    const {result} = renderHook(() => useLazySearchPages(['codes'], fetch, '', 50), {wrapper});

    await waitFor(() => expect(result.current.items).toHaveLength(50));
    act(() => result.current.loadMore());
    await waitFor(() => expect(result.current.items).toHaveLength(100));
    act(() => result.current.loadMore());
    await waitFor(() => expect(result.current.items).toHaveLength(120));
    act(() => result.current.loadMore());

    expect(fetch).toHaveBeenCalledTimes(3);
    expect(fetch).toHaveBeenLastCalledWith({page: 3, pageSize: 50, search: undefined});
  });

  it('sends nothing while disabled', () => {
    const fetch = vi.fn(fetchPage);
    const {result} = renderHook(() => useLazySearchPages(['codes-off'], fetch, '', 50, false), {wrapper});

    act(() => result.current.loadMore());

    expect(fetch).not.toHaveBeenCalled();
    expect(result.current.items).toEqual([]);
  });
});
