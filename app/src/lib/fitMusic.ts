// «Ajustar a la música»: the film is exactly as long as its music. The engine does the fitting (`Retimer`, `MusicFit`); this file reads what
// the fit looks like (the same numbers as `MusicFit.Report`) and builds the one-step edits that offer a way out when the limits stop an exact fit.
import { hasIntroText, musicLength, musicSongs, setSongs, setTiming, visibleSeconds, withoutRepeats } from './edit';
import { clipSeconds, MIN_STILL_SECONDS, motionModeOf } from './motion';
import type { ServerStep } from './session';
import type { Clip, Film, FitScope, Project, Song, Timing } from './types';

/** Shortest and longest time of a photo, a map or a collage, seconds (the same limits as the engine). */
export const MIN_PHOTO_SECONDS = 1;
export const MAX_PHOTO_SECONDS = 30;

/** Difference in seconds under which the film counts as exactly as long as the music. */
export const FIT_TOLERANCE = 0.05;

/** Shortest piece of a song worth playing when the music is repeated or cut. */
const MIN_PIECE_SECONDS = 4;

export type FitProblem = 'none' | 'videosLongerThanMusic' | 'photosBelowMinimum' | 'musicTooLong';

export interface FitReport {
  active: boolean;
  scope: FitScope;
  musicSeconds: number;
  filmSeconds: number;
  /** Film minus music, seconds: above zero the film runs past the music. */
  miss: number;
  videoSeconds: number;
  photos: number;
  /** Shortest and longest the film can be with photos between their limits. */
  shortest: number;
  longest: number;
  problem: FitProblem;
  photosToDrop: number;
}

export function fitScopeOf(timing: Timing | undefined): FitScope {
  return timing?.fitScope === 'photos' || timing?.fitScope === 'transitions' ? timing.fitScope : 'both';
}

/** Photos, maps and collages scale; videos never do. */
export function isScalable(kind: string): boolean {
  return kind !== 'video';
}

/** As `isScalable`, knowing what the film does with motion photos (`MusicFit.IsScalable`): a motion photo that is only its clip keeps its length like a video. */
export function isScalableClip(film: Film, clip: Clip): boolean {
  return isScalable(clip.kind) && motionModeOf(film, clip) !== 'motion';
}

/** Seconds at the start of a scalable scene that never scale: the clip of a motion photo that goes on to hold the still (`MusicFit.FixedPart`). */
export function fixedPartOf(film: Film, clip: Clip): number {
  return isScalableClip(film, clip) && clip.motion && motionModeOf(film, clip) === 'motion-still' ? clipSeconds(clip.motion, 'motion-still') : 0;
}

/** Seconds before the first clip's own picture starts (the opening slide). */
function lead(film: Film): number {
  if (!hasIntroText(film) || !film.intro) {
    return 0;
  }
  return Math.max(0, (film.intro.duration ?? 0) - (film.intro.transition?.duration ?? 0) / 2);
}

export function fitReport(film: Film): FitReport {
  const clips = film.tracks.visual;
  const music = musicLength(film);
  let videos = 0;
  let photos = 0;
  let slots = 0;
  let floors = 0;
  clips.forEach((c, i) => {
    const visible = visibleSeconds(film, i);
    slots += visible;
    if (isScalableClip(film, c)) {
      photos += 1;
      const own = fixedPartOf(film, c);
      videos += own;
      floors += own > 0 ? Math.min(MIN_PHOTO_SECONDS, MIN_STILL_SECONDS) : MIN_PHOTO_SECONDS;
    } else {
      videos += visible;
    }
  });
  const head = lead(film);
  const filmSeconds = clips.length === 0 ? 0 : head + slots;
  const shortest = head + videos + floors;
  const longest = head + videos + photos * MAX_PHOTO_SECONDS;
  const miss = filmSeconds - music;
  let problem: FitProblem = 'none';
  let photosToDrop = 0;
  if (music > 0 && clips.length > 0) {
    if (miss > FIT_TOLERANCE && shortest > music + FIT_TOLERANCE) {
      problem = head + videos > music + FIT_TOLERANCE ? 'videosLongerThanMusic' : 'photosBelowMinimum';
      if (problem === 'photosBelowMinimum') {
        photosToDrop = Math.ceil((shortest - music - FIT_TOLERANCE) / MIN_PHOTO_SECONDS);
      }
    } else if (miss < -FIT_TOLERANCE && longest < music - FIT_TOLERANCE) {
      problem = 'musicTooLong';
    }
  }
  return { active: film.timing.fitToMusic === true, scope: fitScopeOf(film.timing), musicSeconds: music, filmSeconds, miss, videoSeconds: videos, photos, shortest, longest, problem, photosToDrop };
}

/** Seconds past the music under which the film still counts as ending with it (a fade, a last frame). */
const PAST_MUSIC_SLACK = 1;

/**
 * The film runs past its music because of lengths set by hand (outside «Ajustar a la música», which says so itself): how long each is and
 * by how much. Null when there is no music, nothing is set by hand, or the film ends with the music.
 */
export function runsPastMusic(film: Film): { filmSeconds: number; musicSeconds: number; past: number } | null {
  if (film.timing.fitToMusic === true || !film.tracks.visual.some((c) => c.durationLocked)) {
    return null;
  }
  const report = fitReport(film);
  if (report.musicSeconds <= 0 || report.miss <= PAST_MUSIC_SLACK) {
    return null;
  }
  return { filmSeconds: report.filmSeconds, musicSeconds: report.musicSeconds, past: report.miss };
}

/** Timing with the fit switched on or off; the factors the engine wrote are dropped when it goes off. */
export function withFit(timing: Timing, change: { on?: boolean; scope?: FitScope }): Timing {
  const on = change.on ?? timing.fitToMusic ?? false;
  const next: Timing = { ...timing, fitToMusic: on, fitScope: change.scope ?? fitScopeOf(timing) };
  if (!on) {
    delete next.fitFactor;
    delete next.fitTransitionFactor;
  }
  return next;
}

/** The project with the fit's weights taken out (the times stay as they are): what turning the mode off does. */
export function clearFit(project: Project): Project {
  const strip = <T extends { fitWeight?: number | null }>(item: T): T => {
    if (item.fitWeight === undefined) {
      return item;
    }
    const { fitWeight: _gone, ...rest } = item;
    return rest as T;
  };
  return {
    ...project,
    films: project.films.map((film, index) =>
      index > 0
        ? film
        : {
            ...film,
            tracks: { ...film.tracks, visual: film.tracks.visual.map((c) => ({ ...strip(c), transition: c.transition ? strip(c.transition) : c.transition })) },
          },
    ),
  };
}

/** The film without the repeats that filled its fixed photo time: it is fitted to its songs. */
function onItsSongs(project: Project): Project {
  const songs = project.films[0] ? musicSongs(project.films[0]) : [];
  return withoutRepeats(songs) === songs ? project : setSongs(project, withoutRepeats(songs));
}

/** «Ajustar ahora»: the film as long as its music, once. */
export function fitOnce(project: Project): { project: Project; step: ServerStep } {
  const timing = withFit(project.films[0]!.timing, {});
  return { project: setTiming(onItsSongs(project), timing), step: { kind: 'retime', timing, fitNow: true } };
}

/** What gives way when the film is fitted; it is fitted again if the fit is on. */
export function setFitScope(project: Project, scope: FitScope): { project: Project; step: ServerStep } {
  const timing = withFit(project.films[0]!.timing, { scope });
  return { project: setTiming(project, timing), step: timing.fitToMusic ? { kind: 'retime', timing } : { kind: 'none' } };
}

/** «Mantener ajustada»: the film goes on being as long as its music after every change. Off, the times stay as they are. */
export function keepFitted(project: Project, on: boolean): { project: Project; step: ServerStep } {
  const timing = withFit(project.films[0]!.timing, { on });
  return on ? { project: setTiming(onItsSongs(project), timing), step: { kind: 'retime', timing, fitNow: true } } : { project: setTiming(clearFit(project), timing), step: { kind: 'none' } };
}

/** Played length of a playlist: every song except the last overlaps the next by the crossfade. */
function playlistSeconds(songs: Song[], crossfade: number): number {
  return songs.length === 0 ? 0 : songs.reduce((sum, s) => sum + s.duration, 0) - crossfade * (songs.length - 1);
}

function crossfadeOf(film: Film): number {
  return film.tracks.audio.find((t) => t.kind === 'music')?.crossfade ?? 0;
}

function songsOf(film: Film): Song[] {
  return film.tracks.audio.find((t) => t.kind === 'music')?.songs ?? [];
}

/** What the film needs when its photos keep their proportions: the opening slide, the videos and every photo at its weight (or the time it has). */
export function neededSeconds(film: Film): number {
  let sum = lead(film);
  film.tracks.visual.forEach((c, i) => {
    if (!isScalableClip(film, c)) {
      sum += visibleSeconds(film, i);
      return;
    }
    const own = fixedPartOf(film, c);
    sum += own + Math.max(own > 0 ? Math.min(MIN_PHOTO_SECONDS, MIN_STILL_SECONDS) : MIN_PHOTO_SECONDS, c.fitWeight ?? visibleSeconds(film, i) - own);
  });
  return sum;
}

/**
 * «Repetir la música»: plays the playlist again (songs as they are played now, nothing else touched) until the music reaches what the film needs;
 * the last repeat is cut to fit. Null when there is nothing to repeat or the music already reaches.
 */
export function repeatMusic(film: Film): Song[] | null {
  const songs = withoutRepeats(songsOf(film));
  const crossfade = crossfadeOf(film);
  const needed = neededSeconds(film);
  if (songs.length === 0) {
    return null;
  }
  let total = playlistSeconds(songs, crossfade);
  if (total >= needed - FIT_TOLERANCE) {
    return null;
  }
  const result = [...songs];
  for (let k = 0; k < 400 && total < needed - FIT_TOLERANCE; k++) {
    const original = songs[k % songs.length]!;
    const length = original.duration;
    const copy: Song = { ...original, fadeIn: 0, envelope: [] };
    if (total + length - crossfade >= needed) {
      const rest = Math.max(MIN_PIECE_SECONDS, needed - total + crossfade);
      result.push({ ...copy, duration: Math.min(length, Math.round(rest * 1000) / 1000) });
      break;
    }
    result.push(copy);
    total += length - crossfade;
  }
  return result;
}

/**
 * Cuts the music to `seconds` (whole songs after it go, the last one is shortened) and gives the end a fade-out.
 * Used when the music is longer than the photos can fill, and when the person lets the music end first.
 */
export function trimMusicTo(film: Film, seconds: number): Song[] | null {
  const songs = withoutRepeats(songsOf(film));
  const crossfade = crossfadeOf(film);
  if (songs.length === 0 || playlistSeconds(songs, crossfade) <= seconds + FIT_TOLERANCE) {
    return null;
  }
  const result: Song[] = [];
  let start = 0;
  for (const song of songs) {
    const left = seconds - start;
    if (left < MIN_PIECE_SECONDS && result.length > 0) {
      break;
    }
    if (song.duration >= left) {
      result.push({ ...song, duration: Math.round(left * 1000) / 1000, fadeOut: Math.max(song.fadeOut ?? 0, Math.min(4, left / 2)) });
      return result;
    }
    result.push(song);
    start += song.duration - crossfade;
  }
  const last = result[result.length - 1];
  if (last) {
    result[result.length - 1] = { ...last, fadeOut: Math.max(last.fadeOut ?? 0, Math.min(4, last.duration / 2)) };
  }
  return result;
}

/**
 * The songs of the film played to their end (from where each one starts), given the real length of each file. Null when no song is cut or a length
 * is not known yet. This is the music the person chose, before the automatic edit shortened it to the pictures.
 */
export function wholeSongs(film: Film, lengths: ReadonlyMap<string, number>): Song[] | null {
  const songs = withoutRepeats(songsOf(film));
  if (songs.length === 0 || songs.some((s) => !(lengths.get(s.file)! > 0))) {
    return null;
  }
  let cut = false;
  const whole = songs.map((s) => {
    const rest = Math.round((lengths.get(s.file)! - (s.in ?? 0)) * 1000) / 1000;
    if (rest > s.duration + 0.5) {
      cut = true;
      return { ...s, duration: rest };
    }
    return s;
  });
  return cut ? whole : null;
}

/** Played length of the given songs with the film's crossfade. */
export function songsSeconds(film: Film, songs: Song[]): number {
  return playlistSeconds(songs, crossfadeOf(film));
}

/** «Dejar que la música acabe antes»: the last song fades out where it ends (the film goes on a little longer). */
export function fadeMusicEnd(film: Film): Song[] | null {
  const songs = songsOf(film);
  const last = songs[songs.length - 1];
  if (!last) {
    return null;
  }
  const fade = Math.min(4, last.duration / 2);
  if ((last.fadeOut ?? 0) >= fade - 0.01) {
    return null;
  }
  return [...songs.slice(0, -1), { ...last, fadeOut: fade }];
}

/**
 * Photos to leave out so the rest reach their minimum: evenly spaced among the photos that are not locked by hand,
 * never the first or the last scene, never a video, map or collage.
 */
export function photosToLeaveOut(film: Film, count: number): string[] {
  const clips = film.tracks.visual;
  const candidates = clips.filter((c, i) => c.kind === 'photo' && !c.durationLocked && !c.locked && i > 0 && i < clips.length - 1);
  const wanted = Math.min(count, candidates.length);
  if (wanted <= 0) {
    return [];
  }
  const picked = new Set<string>();
  for (let k = 0; k < wanted; k++) {
    picked.add(candidates[Math.floor(((k + 0.5) * candidates.length) / wanted)]!.id);
  }
  return [...picked];
}
