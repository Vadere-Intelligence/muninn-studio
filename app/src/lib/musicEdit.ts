// Changing the songs of a film that is already made: every way of doing it (the list, the strip under the preview, the timeline, a file dropped, Muninn's
// music) goes through here, so all of them put the film together again on the new music.
import { musicSongs, setSongs } from './edit';
import type { ServerStep } from './session';
import type { Project, Song } from './types';

/** What the engine is asked for when the songs change (`project.update` with `newMusic`): cuts on the new beats, new lengths, and the film ends with its music. */
export const NEW_MUSIC: ServerStep = { kind: 'update', options: { newMusic: true } };

function sameSong(a: Song, b: Song): boolean {
  return a.file === b.file && a.duration === b.duration && (a.in ?? 0) === (b.in ?? 0);
}

/**
 * The film with another list of songs. The automatic edit cuts the last song where the pictures end: when it is no longer the last one it plays to its
 * end again (length 0 = the engine reads the file), unless its length is the person's (`whole`). A film fitted to its music keeps every length as the person left it.
 */
export function arrangeSongs(project: Project, change: (songs: Song[]) => Song[]): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  const current = musicSongs(film);
  const next = change(current);
  if (next === current) {
    return project;
  }
  const last = current[current.length - 1];
  const fitted = film.timing.fitToMusic === true || !!film.timing.fitStamp;
  const songs = next.map((s, i) => (last && !fitted && i < next.length - 1 && !s.loop && !s.whole && sameSong(s, last) ? { ...s, duration: 0 } : s));
  if (film.tracks.audio.some((t) => t.kind === 'music')) {
    return setSongs(project, songs);
  }
  const audio = [{ id: 'music', kind: 'music' as const, volume: 1, songs }, ...film.tracks.audio];
  return { ...project, films: [{ ...film, tracks: { ...film.tracks, audio } }, ...project.films.slice(1)] };
}

/** `songs` after the ones the film has. With music already there they are heard whole; the first music of a film follows the pictures, as when the film is made. */
export function withAdded(current: Song[], songs: Song[]): Song[] {
  if (songs.length === 0) {
    return current;
  }
  return [...current, ...(current.length > 0 ? songs.map((s) => ({ ...s, whole: true })) : songs)];
}

/** The songs asked for that the engine left out of the film (a fixed photo time, or photos that cannot last that long). */
export function leftOut(asked: readonly Song[], film: { tracks: Project['films'][number]['tracks'] }): Song[] {
  const used = new Set(film.tracks.audio.filter((a) => a.kind === 'music').flatMap((a) => a.songs.map((s) => s.file)));
  return asked.filter((s, i) => !used.has(s.file) && asked.findIndex((o) => o.file === s.file) === i);
}
