// Language handling shared by the main process, the UI and the tests: which language to use, how a message is looked up and filled in.
// No catalogue is imported here (the callers bring their own), so this file stays tiny and free of Electron and React.

export type Locale = 'en' | 'es';
/** What the person chose in Settings: follow the system or force a language. */
export type LanguagePref = 'auto' | Locale;

export const LOCALES: readonly Locale[] = ['en', 'es'];
export const LANGUAGE_PREFS: readonly LanguagePref[] = ['auto', 'en', 'es'];

/** The BCP 47 tag handed to `Intl`: British English and Spanish as spoken in Spain. */
export const INTL_TAG: Record<Locale, string> = { en: 'en-GB', es: 'es-ES' };

export function isLocale(value: unknown): value is Locale {
  return value === 'en' || value === 'es';
}

export function isLanguagePref(value: unknown): value is LanguagePref {
  return value === 'auto' || isLocale(value);
}

/** The language for a system locale such as `es-ES`, `es_MX`, `ca` or `en-US`: Spanish for any `es*`, English for the rest. */
export function localeFromSystem(tag: string | null | undefined): Locale {
  const primary = (tag ?? '').trim().toLowerCase().split(/[-_.@]/)[0];
  return primary === 'es' ? 'es' : 'en';
}

/** The language to show: the forced one, otherwise the one of the system. */
export function resolveLanguage(pref: LanguagePref | null | undefined, systemTag: string | null | undefined): Locale {
  return pref === 'en' || pref === 'es' ? pref : localeFromSystem(systemTag);
}

export type Params = Readonly<Record<string, string | number>>;

/** A catalogue is a flat map from key to text. Plural keys carry the CLDR category as suffix: `files_one`, `files_other`. */
export type Catalog = Readonly<Record<string, string>>;

const PLURAL_SUFFIX = /_(zero|one|two|few|many|other)$/;

/** The message keys a catalogue offers: plural variants (`files_one`, `files_other`) count as the one key `files`. */
export type MessageKey<C> = (keyof C & string) extends infer K ? (K extends `${infer B}_${'zero' | 'one' | 'two' | 'few' | 'many' | 'other'}` ? B : K) : never;

export function messageKeys(catalog: Catalog): string[] {
  return [...new Set(Object.keys(catalog).map((k) => k.replace(PLURAL_SUFFIX, '')))];
}

const rules = new Map<Locale, Intl.PluralRules>();

function pluralCategory(locale: Locale, count: number): Intl.LDMLPluralRule {
  let rule = rules.get(locale);
  if (!rule) {
    rule = new Intl.PluralRules(INTL_TAG[locale]);
    rules.set(locale, rule);
  }
  return rule.select(count);
}

/** Fills `{name}` placeholders. A placeholder without a value stays as written, so a missing value is visible and not silently empty. */
export function interpolate(text: string, params?: Params): string {
  if (!params) {
    return text;
  }
  return text.replace(/\{(\w+)\}/g, (whole, name: string) => (name in params ? String(params[name]) : whole));
}

/**
 * The text for `key`, with the plural form chosen by `params.count` when there is one.
 * Looks in the given catalogues in order (the language shown, then the fallback); an unknown key comes back as itself.
 */
export function translate(catalogs: readonly Catalog[], locale: Locale, key: string, params?: Params): string {
  const count = params && typeof params.count === 'number' ? params.count : null;
  for (const catalog of catalogs) {
    if (count !== null) {
      const hit = catalog[`${key}_${pluralCategory(locale, count)}`] ?? catalog[`${key}_other`];
      if (hit !== undefined) {
        return interpolate(hit, params);
      }
    }
    const plain = catalog[key];
    if (plain !== undefined) {
      return interpolate(plain, params);
    }
  }
  return key;
}
