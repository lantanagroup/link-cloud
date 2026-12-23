import {afterEach, describe, expect, it, vi} from 'vitest';
import {saveBlob} from './saveBlob';

describe('saveBlob', () => {
  afterEach(() => vi.restoreAllMocks());

  it('clicks a detached link named for the file, then frees the object URL', () => {
    URL.createObjectURL = vi.fn(() => 'blob:packet');
    URL.revokeObjectURL = vi.fn();
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      expect(this.download).toBe('packet.zip');
      expect(this.href).toBe('blob:packet');
      expect(this.isConnected).toBe(false);
    });

    saveBlob(new Blob(['zip']), 'packet.zip');

    expect(click).toHaveBeenCalledOnce();
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:packet');
  });
});
