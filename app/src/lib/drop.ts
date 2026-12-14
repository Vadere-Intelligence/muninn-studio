import type { PathInfo } from '@shared/api';

/** What a drop of files from the system holds, sorted the way the start screen and the editor use it. */
export interface DroppedFiles {
  audio: string[];
  media: string[];
  folder: string | null;
  project: string | null;
  /** Files Muninn cannot use (neither a song, a photo, a video, a folder nor a project). */
  other: string[];
}

/** A MIME type that says «sound». On Linux it often comes empty or as application/octet-stream, so it only backs up the extension. */
export function isAudioMime(type: string | undefined | null): boolean {
  return typeof type === 'string' && type.toLowerCase().startsWith('audio/');
}

/**
 * Sorts what main's `fs:classify` said about each dropped path. Main goes by the extension; a file it could not place
 * whose own MIME type says audio (an .aiff, an .oga…) is still taken as a song: the engine reads it, or the panel says
 * the song cannot be used.
 * @param mimes the browser's MIME type of each path (File.type), when known.
 */
export function sortDrop(infos: readonly PathInfo[], mimes: Readonly<Record<string, string>> = {}): DroppedFiles {
  const out: DroppedFiles = { audio: [], media: [], folder: null, project: null, other: [] };
  for (const info of infos) {
    if (!info.path) {
      continue;
    }
    switch (info.kind) {
      case 'audio':
        out.audio.push(info.path);
        break;
      case 'photo':
      case 'video':
        out.media.push(info.path);
        break;
      case 'folder':
        out.folder ??= info.path;
        break;
      case 'project':
        out.project ??= info.path;
        break;
      default:
        (isAudioMime(mimes[info.path]) ? out.audio : out.other).push(info.path);
    }
  }
  return out;
}

/** The attribute that marks the music panel as the place where songs land. */
export const SONGS_DROP_ZONE = 'songs';

/** True when the pointer is over the music panel (an element inside `[data-drop-zone="songs"]`). */
export function overSongsZone(target: EventTarget | null): boolean {
  const el = target as { closest?: (selector: string) => unknown } | null;
  return typeof el?.closest === 'function' && el.closest(`[data-drop-zone="${SONGS_DROP_ZONE}"]`) != null;
}

/**
 * Which part of the start screen lights up while files are dragged over it. During the drag the browser shows only the
 * MIME types, not the names, and on Linux those may be empty: so the music panel lights up when the pointer is over it,
 * or when every dragged item says it is audio.
 */
export function startDropTarget(target: EventTarget | null, types: readonly string[]): 'songs' | 'folder' {
  if (overSongsZone(target)) {
    return 'songs';
  }
  return types.length > 0 && types.every(isAudioMime) ? 'songs' : 'folder';
}

/** The paths and MIME types of the files of a drop (`pathFor` is `window.muninn.pathForFile`; it gives '' for files that are not on disk). */
export function droppedPaths(files: ArrayLike<File>, pathFor: (f: File) => string): { paths: string[]; mimes: Record<string, string> } {
  const paths: string[] = [];
  const mimes: Record<string, string> = {};
  for (const file of Array.from(files)) {
    const p = pathFor(file);
    if (p) {
      paths.push(p);
      mimes[p] = file.type;
    }
  }
  return { paths, mimes };
}
