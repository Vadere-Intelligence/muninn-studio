// Changing the songs of a film that is already made: every way of doing it (the list, the strip under the preview, the timeline, a file dropped, Muninn's
// music, «Alargar la película», «Ajustar a la música») goes through here, so all of them put the film together again on the new music.
import { musicSongs, setSongs, visibleSeconds, withoutRepeats } from './edit';
import type { ServerStep, Session } from './session';
import type { Film, Project, Song, SongInfo } from './types';

type UpdateStep = Extract<ServerStep, { kind: 'update' }>;

/** What the engine is asked for when the songs change (`project.update` with `newMusic`): cuts on the new beats, new lengths, and the film ends with its music. */
export const NEW_MUSIC = { kind: 'update', options: { newMusic: true } } as const satisfies UpdateStep;

/** The same, with the film as long as all of its songs (a one-off fit): the songs come with the length they are to be heard for. */
export const NEW_MUSIC_FITTED = { kind: 'update', options: { newMusic: true, fitNow: true } } as const satisfies UpdateStep;

export function asksForNewMusic(step: ServerStep): step is UpdateStep {
  return step.kind === 'update' && step.options?.newMusic === true;
}

/**
 * Whether what is asked of the engine must be done before the film is written: new songs, or any change of a film whose songs were changed. There the engine keeps
 * what is over the scenes on them, and until it has answered everything is where the scenes of before had it.
 */
export function mustBeMade(step: ServerStep, film: Film | undefined): boolean {
  return asksForNewMusic(step) || (step.kind !== 'none' && film?.timedTo?.arranged === true);
}

/** A film on new songs whose scenes are not the ones the engine left: it was written halfway through an edit. */
function halfway(film: Film): boolean {
  const known = film.timedTo?.arranged ? film.timedTo.scenes : null;
  const clips = film.tracks.visual;
  return !!known && clips.length > 0 && (known.length !== clips.length || known.some((s, i) => s.id !== clips[i]!.id || Math.abs(s.seconds - visibleSeconds(film, i)) > 0.02));
}

/** The section that was left halfway (an undo step written before the engine had answered: a song without a length, scenes it did not hear of), with what it still needs. */
export function unmadeFilm(doc: Project): { step: ServerStep; section: string } | undefined {
  const film = doc.films.find((f) => musicSongs(f).some((s) => !(s.duration > 0)));
  if (film) {
    return { step: NEW_MUSIC, section: film.id };
  }
  const left = doc.films.find(halfway);
  return left && { step: { kind: 'update' }, section: left.id };
}

function sameSong(a: Song, b: Song): boolean {
  return a.file === b.file && a.duration === b.duration && (a.in ?? 0) === (b.in ?? 0);
}

/**
 * The film with another list of songs. The automatic edit cuts the last song where the pictures end: when it is no longer the last one it plays to its
 * end again (length 0 = the engine reads the file), unless its length is the person's (`whole`). A film fitted to its music, or that is going to be (`fit`),
 * keeps every length as it is. The repeats that fill a fixed photo time are not songs of the list: they never go with the new one, and the engine makes them again.
 */
export function arrangeSongs(project: Project, change: (songs: Song[]) => Song[], fit = false): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  const heard = musicSongs(film);
  const asked = change(heard);
  const current = withoutRepeats(heard);
  const next = withoutRepeats(asked);
  if (asked === heard || (current !== heard && next.length === current.length && next.every((s, i) => s === current[i]))) {
    return project;
  }
  // (with repeats after it the last song was not cut)
  const last = current === heard ? current[current.length - 1] : undefined;
  const fitted = fit || film.timing.fitToMusic === true || !!film.timing.fitStamp;
  const songs = next.map((s, i) => (last && !fitted && i < next.length - 1 && !s.loop && !s.whole && sameSong(s, last) ? { ...s, duration: 0 } : s));
  if (film.tracks.audio.some((t) => t.kind === 'music')) {
    return setSongs(project, songs);
  }
  const audio = [{ id: 'music', kind: 'music' as const, volume: 1, songs }, ...film.tracks.audio];
  return { ...project, films: [{ ...film, tracks: { ...film.tracks, audio } }, ...project.films.slice(1)] };
}

/** Changes the songs of the film on screen, in one step (one undo). Gives back the songs asked for, or null when there was nothing to change. */
export function changeMusic(session: Pick<Session, 'current' | 'edit'>, change: (songs: Song[]) => Song[], step: UpdateStep = NEW_MUSIC): Song[] | null {
  const now = session.current();
  const next = arrangeSongs(now, change, step.options?.fitNow === true);
  if (next === now) {
    return null;
  }
  session.edit(() => next, step);
  return musicSongs(next.films[0]!);
}

/** Song files as they go into a film (`media.songs`): from their beginning, for as long as they last. */
export function songsOf(files: readonly SongInfo[]): Song[] {
  return files.map((s) => ({ file: s.file, in: 0, duration: 0, title: s.title, artist: s.artist }));
}

/** `songs` after the ones the film has. With music already there they are heard whole; the first music of a film follows the pictures, as when the film is made. */
export function withAdded(current: Song[], songs: Song[]): Song[] {
  if (songs.length === 0) {
    return current;
  }
  return [...current, ...(current.length > 0 ? songs.map((s) => ({ ...s, whole: true })) : songs)];
}

type Music = { tracks: Project['films'][number]['tracks'] };

/** The songs asked for that the engine left out of the film (a fixed photo time, or photos that cannot last that long). */
export function leftOut(asked: readonly Song[], film: Music): Song[] {
  const used = new Set(film.tracks.audio.filter((a) => a.kind === 'music').flatMap((a) => a.songs.map((s) => s.file)));
  return asked.filter((s, i) => !used.has(s.file) && asked.findIndex((o) => o.file === s.file) === i);
}

/** What the engine did not play of the songs asked for: the ones left out, and the last one of the film when it was cut short, with the length it was asked for. */
export interface NotPlayed {
  missing: Song[];
  cut: { song: Song; duration: number } | null;
}

export function notPlayed(asked: readonly Song[], film: Music): NotPlayed {
  const last = film.tracks.audio.find((a) => a.kind === 'music')?.songs.at(-1);
  const wanted = last && asked.findLast((s) => s.file === last.file && (s.in ?? 0) === (last.in ?? 0));
  return { missing: leftOut(asked, film), cut: last && wanted && !last.loop && !last.repeat && (wanted.duration === 0 || wanted.duration > last.duration) ? { song: last, duration: wanted.duration } : null };
}

/**
 * «Alargar la película»: the songs the film has now, in the order they are in now, and after them the ones that were left out. The one the engine had cut short
 * plays as it was asked for, unless the person has touched it since.
 */
export function withNotPlayed(current: Song[], { missing, cut }: NotPlayed): Song[] {
  const back = missing.filter((m) => !current.some((s) => s.file === m.file));
  return [...withoutRepeats(current).map((s) => (cut && sameSong(s, cut.song) ? { ...s, duration: cut.duration } : s)), ...back];
}

/** Where the song at `index` is after the songs have changed (null: it is not there any more). The same file can be there twice; a repeat is not the song. */
export function followSong(before: readonly Song[], after: readonly Song[], index: number): number | null {
  const song = before[index];
  if (!song) {
    return null;
  }
  const same = after.indexOf(song);
  if (same >= 0) {
    return same;
  }
  // the client replaces the song that got another length, and the engine all of them: then it is told by its file and which of its copies it is
  const copies = after.flatMap((s, i) => (s.file === song.file && !s.repeat ? [i] : []));
  const fresh = copies.filter((i) => !before.includes(after[i]!));
  const nth = before.slice(0, index).filter((s) => s.file === song.file && !s.repeat).length;
  return (fresh.length === 1 ? fresh[0] : copies[nth]) ?? null;
}
