// The language of the main process (dialogs, notifications, window title) and the one handed to the UI and to the .NET server.
// The person's choice lives in config.json next to the other app settings; MUNINN_LANG (en | es) overrides it (tests, support).
import { isLanguagePref, resolveLanguage, translate, type LanguagePref, type Locale, type Params } from '../shared/i18n';
import { en, es, type TKey } from '../src/locales';

export interface LanguageState {
  /** What the person chose: `auto` follows the system. */
  pref: LanguagePref;
  /** The language actually used. */
  locale: Locale;
  /** The language of the system, whatever was chosen (shown in Settings next to «Automatic»). */
  system: Locale;
}

/** The preference to use: the environment wins over the saved one, and anything unknown means «auto». */
export function effectivePref(saved: unknown, env: string | undefined = process.env.MUNINN_LANG): LanguagePref {
  const forced = (env ?? '').trim().toLowerCase();
  if (forced === 'en' || forced === 'es') {
    return forced;
  }
  return isLanguagePref(saved) ? saved : 'auto';
}

export function languageState(saved: unknown, systemTag: string, env?: string): LanguageState {
  const pref = effectivePref(saved, env);
  return { pref, locale: resolveLanguage(pref, systemTag), system: resolveLanguage('auto', systemTag) };
}

let current: Locale = 'es';

export function setMainLocale(locale: Locale): void {
  current = locale;
}

export function mainLocale(): Locale {
  return current;
}

/** A message of the main process in the active language. */
export function tm(key: TKey, params?: Params): string {
  return translate([current === 'en' ? en : es, en, es], current, key, params);
}
