import { useCallback, useEffect, useState } from 'react';

export type Theme = 'dark' | 'light';

function systemTheme(): Theme {
  return window.matchMedia('(prefers-color-scheme: light)').matches ? 'light' : 'dark';
}

function stored(): Theme | null {
  try {
    const v = localStorage.getItem('muninn.theme');
    return v === 'dark' || v === 'light' ? v : null;
  } catch {
    return null;
  }
}

/** Dark by default; follows the system until the person picks one with the toggle. */
export function useTheme(): { theme: Theme; toggle: () => void } {
  const [choice, setChoice] = useState<Theme | null>(stored);
  const [system, setSystem] = useState<Theme>(systemTheme);
  useEffect(() => {
    const query = window.matchMedia('(prefers-color-scheme: light)');
    const handler = (): void => setSystem(query.matches ? 'light' : 'dark');
    query.addEventListener('change', handler);
    return () => query.removeEventListener('change', handler);
  }, []);
  const theme = choice ?? system;
  useEffect(() => {
    document.documentElement.dataset.theme = theme;
  }, [theme]);
  const toggle = useCallback(() => {
    const next: Theme = theme === 'dark' ? 'light' : 'dark';
    setChoice(next);
    try {
      localStorage.setItem('muninn.theme', next);
    } catch {
      // storage unavailable: the choice lasts for this session
    }
  }, [theme]);
  return { theme, toggle };
}
