import {readFileSync} from 'node:fs';
import {resolve} from 'node:path';
import i18next from 'i18next';
import {describe, expect, it} from 'vitest';
import bundledOnboarding from './bundled/onboarding.json';

type Tree = {[key: string]: string | Tree};

const BFF_LOCALIZATION = resolve(__dirname, '../../../../NHSN-App-BFF/Localization');
const LOCALES = ['en-US', 'es'] as const;
const PLACEHOLDER = /\{\{\s*(\w+)\s*\}\}/g;

const readBff = (locale: string): Tree => JSON.parse(readFileSync(resolve(BFF_LOCALIZATION, locale, 'onboarding.json'), 'utf-8')) as Tree;

function flatten(tree: Tree, prefix = ''): Record<string, string> {
  return Object.entries(tree).reduce<Record<string, string>>((flat, [key, value]) => {
    const path = prefix + key;
    return typeof value === 'string' ? {...flat, [path]: value} : {...flat, ...flatten(value, path + '.')};
  }, {});
}

const placeholders = (text: string) => [...text.matchAll(PLACEHOLDER)].map(match => match[1]).sort();
const poiKeys = (tree: Tree) => flatten(tree['poi'] as Tree, 'poi.');

const bundled = poiKeys(bundledOnboarding as Tree);
const english = poiKeys(readBff('en-US'));
const spanish = poiKeys(readBff('es'));

describe('Poi step localization', () => {
  it('serves the same Poi keys and text from the BFF as the bundled en-US copy', () => {
    expect(english).toEqual(bundled);
  });

  it('translates every Poi key into Spanish and nothing else', () => {
    expect(Object.keys(spanish).sort()).toEqual(Object.keys(english).sort());
  });

  it.each(Object.keys(english))('keeps the placeholders of %s in Spanish', key => {
    expect(placeholders(spanish[key])).toEqual(placeholders(english[key]));
  });

  it.each(Object.keys(english))('writes Spanish for %s that differs from the English', key => {
    const isWordless = !/[A-Za-zÁÉÍÓÚáéíóúñ]/.test(english[key].replace(PLACEHOLDER, ''));
    if (!isWordless) {
      expect(spanish[key]).not.toBe(english[key]);
    }
  });

  it('gives the census download its four header names in both languages, the Spanish ones translated', () => {
    const headers = (locale: string) => flatten(readBff(locale)['poiExport'] as Tree, 'poiExport.');
    const keys = ['poiExport.headers.admitDate', 'poiExport.headers.firstName', 'poiExport.headers.id', 'poiExport.headers.lastName'];

    expect(Object.keys(headers('en-US')).sort()).toEqual(keys);
    expect(Object.keys(headers('es')).sort()).toEqual(keys);
    keys.forEach(key => expect(headers('es')[key]).not.toBe(headers('en-US')[key]));
  });

  describe.each(LOCALES)('rendering in %s', locale => {
    const values = {ehr: 'Epic', minMinutes: 5, maxHours: 24, maxMinutes: 59, time: '25 Dec, 10:00', lists: 6, list: 'Admit', id: 'L1', count: 5, files: 2, patients: 3, file: 'census.dat', value: '1 h', total: 2};

    it.each(Object.keys(english))('fills in every placeholder of %s', key => {
      const instance = i18next.createInstance();
      void instance.init({lng: locale, resources: {[locale]: {onboarding: readBff(locale)}}, defaultNS: 'onboarding', ns: ['onboarding'], initImmediate: false});

      const text = instance.t(key, values);

      expect(text).not.toContain('{{');
      expect(text).not.toBe(key);
    });
  });
});
