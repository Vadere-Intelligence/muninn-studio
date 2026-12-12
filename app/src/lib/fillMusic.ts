// «Alargar la película hasta que acabe la música»: the automatic edit ends a film with its pictures and cuts the music that is left over (trailing
// songs are left out, the last one heard is shortened). This puts every chosen song back, each to its end, so the film can be fitted to all of it.
import { musicSongs } from './edit';
import { originalTitles } from './libraryTitles';
import { rpc } from './rpc';
import type { Project, Song, SongInfo } from './types';

/**
 * The chosen songs in their order, all of them and each played to its end. Songs already in the film keep everything they have (credit, volume)
 * except their length; a left-out song of Muninn's library comes with its credit (`libraryIds` maps its file to its library id). Null when nothing
 * was cut or left out, or when a song cannot be read.
 */
export async function fullPlaylist(project: Project, files: string[], libraryIds: Record<string, string> = {}): Promise<Song[] | null> {
  const film = project.films[0];
  if (!film || files.length === 0) {
    return null;
  }
  const current = musicSongs(film);
  const { songs: infos } = await rpc<{ songs: SongInfo[] }>('media.songs', { files }).promise;
  const out: Song[] = [];
  let changed = false;
  for (const file of files) {
    const info = infos.find((i) => i.file === file);
    if (!info || info.error || !(info.duration > 0)) {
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
    const id = libraryIds[file];
    if (id) {
      try {
        const used = await rpc<{ file: string; song: Song | null }>('library.use', { id }).promise;
        if (used.song) {
          const title = (await originalTitles()).get(id) ?? used.song.title;
          out.push({ ...used.song, file, in: 0, duration: info.duration, title });
          continue;
        }
      } catch {
        // without its credit it is still the person's song: it goes in like one of their own files
      }
    }
    out.push({ file, in: 0, duration: info.duration, title: info.title, artist: info.artist });
  }
  return changed && out.length > 0 ? out : null;
}
