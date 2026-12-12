/** «Recuerdos» / «Memories»: films the app proposes from the library (the server side is `memories.*`, see docs/APP_API.md). */
import { useCallback, useEffect, useState } from 'react';
import { INTL_TAG, type Locale } from '@shared/i18n';
import { getLocale } from './i18n';
import { rpc } from './rpc';
import type { ThemeInfo } from './themes';

export type MemoryKind = 'trip' | 'ago' | 'day' | 'person' | 'season';
export type MemorySeason = 'spring' | 'summer' | 'autumn' | 'winter';

export interface MemoryPhoto {
  id: number;
  path: string;
}

export interface Memory {
  /** Stable across rescans: kind, subject and day range. */
  key: string;
  kind: MemoryKind;
  /** Which season a `season` suggestion is about (null or missing for the other kinds). */
  season?: MemorySeason | null;
  title: string;
  /** One line in the style of «¿Por qué?». */
  reason: string;
  /** First and last day, `yyyy-MM-dd`. */
  from: string;
  to: string;
  photos: number;
  videos: number;
  /** The id of the film theme to preselect (`viaje`, `boda`, `navidad`...). */
  theme: string;
  score: number;
  cover: MemoryPhoto;
  thumbs: MemoryPhoto[];
}

export interface MemoryFilm {
  folder: string;
  count: number;
  photos: number;
  videos: number;
  name: string;
  theme: string;
  /** How many devices took the photos and whether their hours were lined up just now (see `devices.*`). */
  devices?: number;
  aligned?: boolean;
}

/** What `onNewFilm` hands the Start screen: the staged folder and the theme to preselect. */
export interface FilmStart {
  folder: string;
  count: number;
  theme: string | null;
}

const KIND_KEYS = {
  trip: 'memories.kind.trip',
  ago: 'memories.kind.ago',
  day: 'memories.kind.day',
  person: 'memories.kind.person',
  season: 'memories.kind.season',
} as const;

/** The catalogue key of the small label of a kind. */
export function kindKey(kind: MemoryKind): (typeof KIND_KEYS)[MemoryKind] {
  return KIND_KEYS[kind] ?? KIND_KEYS.day;
}

const SEASON_KEYS = {
  spring: 'memories.season.spring',
  summer: 'memories.season.summer',
  autumn: 'memories.season.autumn',
  winter: 'memories.season.winter',
} as const;

/** The small label of a card: the kind, or for a season its name («Verano» rather than «Estación»). */
export function labelKey(memory: Pick<Memory, 'kind' | 'season'>): (typeof KIND_KEYS)[MemoryKind] | (typeof SEASON_KEYS)[MemorySeason] {
  if (memory.kind === 'season' && memory.season && memory.season in SEASON_KEYS) {
    return SEASON_KEYS[memory.season];
  }
  return kindKey(memory.kind);
}

function parseDay(day: string): Date | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(day);
  return m ? new Date(Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]))) : null;
}

/**
 * «10–14 may 2025», «28 abr – 3 may 2025», «28 dic 2024 – 3 ene 2025», «14 jun 2025»: the dates of a suggestion in the language in use (month names from Intl,
 * so Spanish says «may» and British English «May»; the day comes first in both).
 */
export function formatRange(from: string, to: string, locale: Locale = getLocale()): string {
  const a = parseDay(from);
  const b = parseDay(to);
  if (!a || !b) {
    return '';
  }
  const tag = INTL_TAG[locale];
  const part = (d: Date, options: Intl.DateTimeFormatOptions): string => new Intl.DateTimeFormat(tag, { timeZone: 'UTC', ...options }).format(d);
  const month = (d: Date): string => part(d, { month: 'short' }).replace(/\.$/, '');
  const sameYear = a.getUTCFullYear() === b.getUTCFullYear();
  const sameMonth = sameYear && a.getUTCMonth() === b.getUTCMonth();
  if (from === to) {
    return `${a.getUTCDate()} ${month(a)} ${a.getUTCFullYear()}`;
  }
  if (sameMonth) {
    return `${a.getUTCDate()}–${b.getUTCDate()} ${month(b)} ${b.getUTCFullYear()}`;
  }
  if (sameYear) {
    return `${a.getUTCDate()} ${month(a)} – ${b.getUTCDate()} ${month(b)} ${b.getUTCFullYear()}`;
  }
  return `${a.getUTCDate()} ${month(a)} ${a.getUTCFullYear()} – ${b.getUTCDate()} ${month(b)} ${b.getUTCFullYear()}`;
}

/** A year-long or season-long suggestion reads better as a month range than as «1 ene – 31 dic 2025»: «2025», «jun – ago 2025». */
export function formatSpan(m: Pick<Memory, 'kind' | 'from' | 'to'>, locale: Locale = getLocale()): string {
  const a = parseDay(m.from);
  const b = parseDay(m.to);
  if (!a || !b) {
    return '';
  }
  if (m.kind === 'person') {
    return String(a.getUTCFullYear());
  }
  if (m.kind === 'season') {
    const tag = INTL_TAG[locale];
    const month = (d: Date): string => new Intl.DateTimeFormat(tag, { timeZone: 'UTC', month: 'short' }).format(d).replace(/\.$/, '');
    const years = a.getUTCFullYear() === b.getUTCFullYear() ? String(b.getUTCFullYear()) : `${a.getUTCFullYear()}–${String(b.getUTCFullYear()).slice(2)}`;
    return `${month(a)} – ${month(b)} ${years}`;
  }
  return formatRange(m.from, m.to, locale);
}

/** The theme to preselect: the suggestion's own when the server knows it, otherwise none (the picker keeps its default). */
export function themeFor(memory: Pick<Memory, 'theme'>, themes: Pick<ThemeInfo, 'id'>[]): string | null {
  return themes.some((t) => t.id === memory.theme) ? memory.theme : null;
}

/** The row never grows beyond `max` cards, best first (the server already sorts them). */
export function visibleMemories(items: Memory[], max = 8): Memory[] {
  return [...items].sort((a, b) => b.score - a.score).slice(0, max);
}

/** Drops a hidden suggestion from the list at once (the server answers with the list that fills the gap). */
export function without(items: Memory[], key: string): Memory[] {
  return items.filter((m) => m.key !== key);
}

export interface MemoriesState {
  items: Memory[];
  loaded: boolean;
  hide: (key: string) => Promise<void>;
  reload: () => void;
}

/**
 * The suggestions of the library. `refreshKey` changes when the library does (a scan ends): the list is asked for again then. An error means no
 * suggestions, never a broken screen.
 */
export function useMemories(refreshKey: string | number = 0, enabled = true): MemoriesState {
  const [items, setItems] = useState<Memory[]>([]);
  const [loaded, setLoaded] = useState(false);
  const [tick, setTick] = useState(0);
  useEffect(() => {
    if (!enabled) {
      return;
    }
    let alive = true;
    const call = rpc<{ items: Memory[] }>('memories.list', {});
    void call.promise
      .then((r) => {
        if (alive) {
          setItems(visibleMemories(r.items ?? []));
          setLoaded(true);
        }
      })
      .catch(() => {
        if (alive) {
          setItems([]);
          setLoaded(true);
        }
      });
    return () => {
      alive = false;
    };
  }, [refreshKey, enabled, tick]);
  const hide = useCallback(async (key: string): Promise<void> => {
    setItems((list) => without(list, key));
    try {
      const r = await rpc<{ items: Memory[] }>('memories.dismiss', { key }).promise;
      setItems(visibleMemories(r.items ?? []));
    } catch {
      setTick((n) => n + 1);
    }
  }, []);
  const reload = useCallback(() => setTick((n) => n + 1), []);
  return { items, loaded, hide, reload };
}

/** Puts the photos of a suggestion in a staging folder (the same path as «Nueva película» of a selection) and says which theme to preselect. */
export function createFilm(key: string, theme?: string | null): Promise<MemoryFilm> {
  return rpc<MemoryFilm>('memories.create', theme ? { key, theme } : { key }).promise;
}
