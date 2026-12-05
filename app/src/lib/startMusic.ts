import { t } from './i18n';
import type { Style } from './types';

/** Library moods, as the category ids of Muninn's own music. */
export type Mood = 'music-happy' | 'music-calm' | 'music-cinematic' | 'music-nostalgic';

/** One song of the library, as `library.list` describes it. */
export interface LibrarySong {
  id: string;
  title: string;
  titleEs: string;
  category: string;
  categoryEs: string;
  duration: number;
  author: string;
}

/** The mood that goes best with each film style (theme). */
const THEME_MOOD: Record<string, Mood> = {
  navidad: 'music-happy',
  cumpleanos: 'music-happy',
  boda: 'music-calm',
  elegante: 'music-calm',
  viaje: 'music-cinematic',
  aventura: 'music-cinematic',
  familia: 'music-nostalgic',
  retro: 'music-nostalgic',
};

/** The mood to suggest for a theme id; null for «Automático» or a theme this list does not know. */
export function moodForTheme(themeId: string | null): Mood | null {
  return themeId ? (THEME_MOOD[themeId] ?? null) : null;
}

/** The two songs to propose for a mood: the ones closest to three minutes (long enough for a film, short enough not to be cut), the same every time. */
export function proposeSongs(items: LibrarySong[], mood: Mood, count = 2): LibrarySong[] {
  return items
    .filter((i) => i.category === mood)
    .sort((a, b) => Math.abs(a.duration - 180) - Math.abs(b.duration - 180) || a.id.localeCompare(b.id))
    .slice(0, count);
}

/** Seconds each photo stays on screen when Muninn decides (the pace of each style). */
const PACE: Record<Style, number> = { soft: 5.5, travel: 4.5, energetic: 3 };

/** Seconds of the opening slide, and a typical clip taken from a video. */
const INTRO_SECONDS = 4.5;
const VIDEO_SECONDS = 6;

/**
 * How long the film will be, roughly: the pictures at their pace, or the music when it is shorter (the film ends with the music).
 * `photoSeconds` is the fixed time from the settings, when there is one.
 */
export function estimateFilmSeconds(opts: { photos: number; videos: number; style: Style; photoSeconds: number | null; musicSeconds: number; intro: boolean }): number {
  const pace = opts.photoSeconds ?? PACE[opts.style];
  const ideal = (opts.intro ? INTRO_SECONDS : 0) + opts.videos * VIDEO_SECONDS + opts.photos * pace;
  return opts.musicSeconds > 0 && opts.photoSeconds === null ? Math.min(ideal, opts.musicSeconds) : ideal;
}

/** «unos 2 minutos», «menos de un minuto»... for people, never a clock. */
export function approximateLength(seconds: number): string {
  if (seconds < 45) {
    return t('music.length.underMinute');
  }
  const minutes = Math.max(1, Math.round(seconds / 60));
  return minutes === 1 ? t('music.length.oneMinute') : t('music.length.minutes', { count: minutes });
}
