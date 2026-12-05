import { describe, expect, it } from 'vitest';
import { en, es } from '../src/locales';
import { interpolate, localeFromSystem, messageKeys, resolveLanguage, translate } from '../shared/i18n';
import { formatBytes, formatDate, formatDuration, formatList, formatNumber } from '../shared/format';
import { effectivePref, languageState } from '../electron/language';

describe('catalogues', () => {
  it('English and Spanish have exactly the same keys', () => {
    expect(Object.keys(en).sort()).toEqual(Object.keys(es).sort());
  });

  it('every plural message has the one and other forms in both languages', () => {
    for (const catalog of [en, es]) {
      for (const key of Object.keys(catalog)) {
        if (key.endsWith('_one')) {
          expect(catalog[`${key.slice(0, -4)}_other` as keyof typeof catalog], key).toBeDefined();
        }
      }
    }
  });

  it('uses the same placeholders in both languages', () => {
    const names = (text: string): string[] => [...text.matchAll(/\{(\w+)\}/g)].map((m) => m[1]!).sort();
    for (const key of Object.keys(es) as (keyof typeof es)[]) {
      expect(names(en[key]), key).toEqual(names(es[key]));
    }
  });

  it('has no empty message', () => {
    for (const catalog of [en, es]) {
      for (const [key, text] of Object.entries(catalog)) {
        expect(text.trim(), key).not.toBe('');
      }
    }
  });
});

describe('locale detection', () => {
  it('is Spanish for any es-* tag and English for the rest', () => {
    for (const tag of ['es', 'es-ES', 'es_MX', 'es-419', 'ES-ar']) {
      expect(localeFromSystem(tag), tag).toBe('es');
    }
    for (const tag of ['en', 'en-GB', 'en-US', 'fr-FR', 'ca-ES', 'gl', 'pt-BR', '', undefined, null]) {
      expect(localeFromSystem(tag), String(tag)).toBe('en');
    }
  });

  it('a forced language beats the system', () => {
    expect(resolveLanguage('en', 'es-ES')).toBe('en');
    expect(resolveLanguage('es', 'en-US')).toBe('es');
    expect(resolveLanguage('auto', 'es-ES')).toBe('es');
    expect(resolveLanguage(undefined, 'de')).toBe('en');
  });

  it('the saved choice beats MUNINN_LANG, which only stands in while nothing is chosen; junk means automatic', () => {
    expect(effectivePref('en', 'es')).toBe('en');
    expect(effectivePref('auto', 'es')).toBe('es');
    expect(effectivePref(undefined, 'en')).toBe('en');
    expect(effectivePref('es', undefined)).toBe('es');
    expect(effectivePref('klingon', undefined)).toBe('auto');
    expect(languageState('auto', 'es-ES', undefined)).toEqual({ pref: 'auto', locale: 'es', system: 'es' });
    expect(languageState('en', 'es-ES', undefined)).toEqual({ pref: 'en', locale: 'en', system: 'es' });
  });
});

describe('messages', () => {
  const catalog = { 'a.files_one': '{count} file', 'a.files_other': '{count} files', 'a.hello': 'Hello {name}', 'a.only': 'x' };

  it('chooses the plural form with the language rules', () => {
    expect(translate([catalog], 'en', 'a.files', { count: 1 })).toBe('1 file');
    expect(translate([catalog], 'en', 'a.files', { count: 0 })).toBe('0 files');
    expect(translate([catalog], 'es', 'a.files', { count: 2 })).toBe('2 files');
  });

  it('fills placeholders and leaves unknown ones visible', () => {
    expect(translate([catalog], 'en', 'a.hello', { name: 'Ana' })).toBe('Hello Ana');
    expect(interpolate('Hi {who}', {})).toBe('Hi {who}');
  });

  it('falls back to the next catalogue and then to the key', () => {
    expect(translate([{}, catalog], 'en', 'a.only')).toBe('x');
    expect(translate([catalog], 'en', 'nope')).toBe('nope');
  });

  it('counts a plural key once', () => {
    expect(messageKeys(catalog).sort()).toEqual(['a.files', 'a.hello', 'a.only']);
  });
});

describe('formatting', () => {
  it('writes numbers and sizes the way each language does', () => {
    expect(formatNumber(1234.5, 'en')).toBe('1,234.5');
    expect(formatNumber(1234.5, 'es')).toBe('1234,5');
    expect(formatBytes(1536 * 1024 * 1024, 'en')).toContain('1.5');
    expect(formatBytes(1536 * 1024 * 1024, 'es')).toContain('1,5');
    expect(formatBytes(0, 'en')).toMatch(/^0\s*byte|^0 B/i);
  });

  it('writes durations and lists', () => {
    expect(formatDuration(3905, 'en')).toMatch(/1\s?h.*5\s?m/);
    expect(formatDuration(45, 'es')).toMatch(/45\s?s/);
    expect(formatList(['a', 'b', 'c'], 'en')).toBe('a, b and c');
    expect(formatList(['a', 'b', 'c'], 'es')).toBe('a, b y c');
  });

  it('writes dates day first in both', () => {
    const d = new Date(2026, 11, 5, 10, 0);
    expect(formatDate(d, 'en')).toBe('05/12/2026');
    expect(formatDate(d, 'es')).toBe('05/12/2026');
    expect(formatDate(d, 'en', 'long')).toBe('5 December 2026');
    expect(formatDate(d, 'es', 'long')).toBe('5 de diciembre de 2026');
  });
});
