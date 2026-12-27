import {act, renderHook} from '@testing-library/react';
import {beforeEach, describe, expect, it, vi} from 'vitest';
import {useFileDownload} from './useFileDownload';

const stub = vi.hoisted(() => ({notifyError: vi.fn(), saveBlob: vi.fn()}));

vi.mock('../notifications/NotificationProvider', () => ({useNotifications: () => ({notifyError: stub.notifyError})}));
vi.mock('./saveBlob', () => ({saveBlob: stub.saveBlob}));

describe('useFileDownload', () => {
  beforeEach(() => {
    stub.notifyError.mockClear();
    stub.saveBlob.mockClear();
  });

  it('saves the file under its name and is not downloading afterwards', async () => {
    const file = new Blob(['xlsx']);
    const {result} = renderHook(() => useFileDownload());

    await act(() => result.current.download(() => Promise.resolve(file), 'full_worksheet.xlsx', 'failed'));

    expect(stub.saveBlob).toHaveBeenCalledWith(file, 'full_worksheet.xlsx');
    expect(stub.notifyError).not.toHaveBeenCalled();
    expect(result.current.downloading).toBe(false);
  });

  it('shows the failure message and saves nothing when the request fails', async () => {
    const {result} = renderHook(() => useFileDownload());

    await act(() => result.current.download(() => Promise.reject(new Error('503')), 'full_worksheet.xlsx', 'The worksheet failed.'));

    expect(stub.saveBlob).not.toHaveBeenCalled();
    expect(stub.notifyError).toHaveBeenCalledWith('The worksheet failed.');
    expect(result.current.downloading).toBe(false);
  });

  it('is downloading while the request is in flight, and ignores a second click', async () => {
    let finish: (file: Blob) => void = () => undefined;
    const fetchFile = vi.fn(() => new Promise<Blob>(resolve => (finish = resolve)));
    const {result} = renderHook(() => useFileDownload());

    let first: Promise<void> = Promise.resolve();
    act(() => {
      first = result.current.download(fetchFile, 'set_up_server_connection.xlsx', 'failed');
    });
    expect(result.current.downloading).toBe(true);

    await act(() => result.current.download(fetchFile, 'set_up_server_connection.xlsx', 'failed'));
    expect(fetchFile).toHaveBeenCalledTimes(1);

    await act(async () => {
      finish(new Blob(['zip']));
      await first;
    });
    expect(result.current.downloading).toBe(false);
    expect(stub.saveBlob).toHaveBeenCalledTimes(1);
  });
});
