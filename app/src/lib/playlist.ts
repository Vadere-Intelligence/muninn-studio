// The whole playlist of a film («fill the music»), without asking the engine for anything: the screen (`fillMusic.ts`) and the agent server use it.
import type { Song, SongInfo } from './types';

/** The chosen songs that are not in the film any more and can be read: the ones that need their credit if they are Muninn's. */
export function leftOutSongs(current: Song[], files: string[], infos: SongInfo[]): string[] {
  return files.filter((file) => readable(infos, file) !== null && !current.some((s) => s.file === file));
}

/**
 * The chosen songs in their order, all of them and each played to its end. Songs already in the film keep everything they have (credit, volume)
 * except their length; a left-out song that `credited` has comes as it is there. Null when nothing was cut or left out.
 */
export function wholePlaylist(current: Song[], files: string[], infos: SongInfo[], credited: ReadonlyMap<string, Song>): Song[] | null {
  const out: Song[] = [];
  let changed = false;
  for (const file of files) {
    const info = readable(infos, file);
    if (!info) {
      continue;
    }
    const existing = current.find((s) => s.file === file);
    if (existing) {
      const rest = Math.round((info.duration - (existing.in ?? 0)) * 1000) / 1000;
      if (rest > existing.duration + 0.5) {
        changed = true;
        out.push({ ...existing, duration: rest });
      } else {
        out.push(existing);
      }
      continue;
    }
    changed = true;
    const known = credited.get(file);
    out.push(known ? { ...known, file, in: 0, duration: info.duration } : { file, in: 0, duration: info.duration, title: info.title, artist: info.artist });
  }
  return changed && out.length > 0 ? out : null;
}

function readable(infos: SongInfo[], file: string): SongInfo | null {
  const info = infos.find((i) => i.file === file);
  return info && !info.error && info.duration > 0 ? info : null;
}
