import { useEffect, useState } from 'react';
import { rpc } from './rpc';
import type { Film, Project } from './types';

/** A film theme as the server describes it (`theme.list`). */
export interface ThemeInfo {
  id: string;
  name: string;
  blurb: string;
  style: 'soft' | 'travel' | 'energetic';
  /** Three colours of the thumbnail: background, background 2 and accent. */
  swatch: [string, string, string];
  /** Font of the title in the thumbnail (the one the opening slide uses). */
  font: string;
  introStyle: string;
  look: string | null;
  lookIntensity: number;
  mapStyle: string;
  captionTemplate: string;
  creditsTemplate: string;
  chapterCaptions: boolean;
  /** Disc menu template the export dialog starts with for this theme. */
  menuTemplate?: string;
}

let cache: Promise<ThemeInfo[]> | null = null;

/** The themes, asked of the server once. Empty until they arrive (or when the server cannot say). */
export function useThemes(): ThemeInfo[] {
  const [themes, setThemes] = useState<ThemeInfo[]>([]);
  useEffect(() => {
    let alive = true;
    cache ??= rpc<{ themes: ThemeInfo[] }>('theme.list', {})
      .promise.then((r) => r.themes)
      .catch(() => {
        cache = null;
        return [];
      });
    void cache.then((t) => alive && setThemes(t));
    return () => {
      alive = false;
    };
  }, []);
  return themes;
}

/** Marks the theme on the project right away (the server then applies the rest and sends the finished film). */
export function markTheme(project: Project, themeId: string | null): Project {
  const film = project.films[0];
  if (!film || (film.theme ?? null) === themeId) {
    return project;
  }
  const next: Film = { ...film, theme: themeId };
  return { ...project, films: [next, ...project.films.slice(1)] };
}

/** Light or dark text for a background colour. */
export function onColor(hex: string): string {
  const n = parseInt(hex.slice(1), 16);
  const r = (n >> 16) & 255;
  const g = (n >> 8) & 255;
  const b = n & 255;
  return 0.299 * r + 0.587 * g + 0.114 * b > 150 ? '#1a1a1a' : '#ffffff';
}
