// The person's language setting: read when the app starts, changed from Settings (applies at once, no restart).
import { useSyncExternalStore } from 'react';
import type { LanguageInfo } from '@shared/api';
import { setLocale } from './i18n';

let info: LanguageInfo = { pref: 'auto', locale: 'es', system: 'es' };
const listeners = new Set<() => void>();

function apply(next: LanguageInfo): void {
  info = next;
  setLocale(next.locale);
  listeners.forEach((l) => l());
}

/** Before the first screen is drawn: the language the main process resolved (saved choice, MUNINN_LANG or the system's). */
export async function initLanguage(): Promise<void> {
  try {
    apply((await window.muninn.appInfo()).language);
  } catch {
    // no main process (a unit test or a plain browser): the default language stays
  }
}

/** Saves the choice and switches every screen to it. */
export async function changeLanguage(pref: LanguageInfo['pref']): Promise<void> {
  apply(await window.muninn.setLanguage(pref));
}

export function useLanguage(): LanguageInfo {
  return useSyncExternalStore(
    (l) => {
      listeners.add(l);
      return () => {
        listeners.delete(l);
      };
    },
    () => info,
    () => info,
  );
}
