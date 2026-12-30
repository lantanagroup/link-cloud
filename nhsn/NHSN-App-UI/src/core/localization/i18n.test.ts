import i18n from 'i18next';
import {expect, it, vi} from 'vitest';
import {ensureI18nInitialized} from './i18n';

it('shows inserted values as entered', async () => {
  vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('offline')));
  try {
    await ensureI18nInitialized({apiBaseUrl: '/api', locale: 'en-US'});
    expect(i18n.t('onboarding:mapEncounterCodes.noResults', {search: "a/b & 'c'"})).toBe("No codes match “a/b & 'c'”");
  } finally {
    vi.unstubAllGlobals();
  }
});
