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

/** Shortest piece of a song worth playing: a song that would start later than this before the end of the film is left out. */
const MIN_PIECE_SECONDS = 4;

/**
 * What the automatic edit will do with the songs chosen (the engine's «pleasant pace»): when the music is longer than the pictures need by more than
 * eight seconds or three photos, the film ends with the pictures, so trailing songs are left out and the last one heard is cut. Null when all the
 * music will play, when a song's length is not known yet or with a fixed photo time (then the film follows the music).
 */
export function musicCut(opts: { photos: number; videos: number; style: Style; photoSeconds: number | null; intro: boolean; songs: { title: string; seconds: number | null }[] }): { filmSeconds: number; leftOut: string[] } | null {
  if (opts.photoSeconds !== null || opts.songs.length === 0 || opts.songs.some((s) => !(s.seconds && s.seconds > 0))) {
    return null;
  }
  const pace = PACE[opts.style];
  const film = estimateFilmSeconds({ ...opts, musicSeconds: 0 });
  const music = opts.songs.reduce((sum, s) => sum + (s.seconds ?? 0), 0);
  if (music - film <= Math.max(8, 3 * pace)) {
    return null;
  }
  const leftOut: string[] = [];
  let start = 0;
  for (const song of opts.songs) {
    if (start > film - MIN_PIECE_SECONDS) {
      leftOut.push(song.title);
    }
    start += song.seconds ?? 0;
  }
  return { filmSeconds: film, leftOut };
}

/** «unos 2 minutos», «menos de un minuto»... for people, never a clock. */
export function approximateLength(seconds: number): string {
  if (seconds < 45) {
    return t('music.length.underMinute');
  }
  const minutes = Math.max(1, Math.round(seconds / 60));
  return minutes === 1 ? t('music.length.oneMinute') : t('music.length.minutes', { count: minutes });
}
