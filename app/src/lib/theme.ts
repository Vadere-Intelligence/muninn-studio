import { useCallback, useEffect, useSyncExternalStore } from 'react';

export type Theme = 'dark' | 'light';
/** What the person chose: a theme, or to follow the system. */
export type ThemeChoice = Theme | 'system';

const KEY = 'muninn.theme';

function systemTheme(): Theme {
  return window.matchMedia('(prefers-color-scheme: light)').matches ? 'light' : 'dark';
}

function stored(): Theme | null {
  try {
    const v = localStorage.getItem(KEY);
    return v === 'dark' || v === 'light' ? v : null;
  } catch {
    return null;
  }
}

// One choice for the whole app: the header button and «Ajustes de Muninn» change the same thing, and every screen redraws.
let choice: Theme | null = typeof window === 'undefined' ? null : stored();
const listeners = new Set<() => void>();

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  const query = window.matchMedia('(prefers-color-scheme: light)');
  query.addEventListener('change', listener);
  return () => {
    listeners.delete(listener);
    query.removeEventListener('change', listener);
  };
}

/** Light, dark or «como el sistema» (null in storage); applies at once everywhere. */
export function setThemeChoice(next: ThemeChoice): void {
  choice = next === 'system' ? null : next;
  try {
    if (choice) {
      localStorage.setItem(KEY, choice);
    } else {
      localStorage.removeItem(KEY);
    }
  } catch {
    // storage unavailable: the choice lasts for this session
  }
  listeners.forEach((l) => l());
}

export function useThemeChoice(): ThemeChoice {
  return useSyncExternalStore(subscribe, () => choice ?? 'system');
}

/** Follows the system until the person picks a theme (the header button or «Ajustes de Muninn»). */
export function useTheme(): { theme: Theme; toggle: () => void } {
  const theme = useSyncExternalStore(subscribe, () => choice ?? systemTheme());
  useEffect(() => {
    document.documentElement.dataset.theme = theme;
  }, [theme]);
  const toggle = useCallback(() => setThemeChoice(theme === 'dark' ? 'light' : 'dark'), [theme]);
  return { theme, toggle };
}
