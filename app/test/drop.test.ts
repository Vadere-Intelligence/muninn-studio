import { describe, expect, it } from 'vitest';
import { droppedPaths, isAudioMime, overSongsZone, sortDrop, startDropTarget } from '../src/lib/drop';
import type { PathInfo } from '../shared/api';

/** A stand-in for a DOM element: `closest` answers for the music panel only when the element is inside it. */
const el = (inSongs: boolean): EventTarget => ({ closest: (sel: string) => (inSongs && sel === '[data-drop-zone="songs"]' ? {} : null) }) as unknown as EventTarget;
const file = (name: string, type: string): File => ({ name, type }) as File;

describe('sortDrop', () => {
  it('takes songs main recognises by extension, whatever their MIME type says', () => {
    const infos: PathInfo[] = [
      { path: '/m/a.mp3', kind: 'audio' },
      { path: '/m/b.flac', kind: 'audio' },
      { path: '/m/c.opus', kind: 'audio' },
      { path: '/m/d.m4a', kind: 'audio' },
    ];
    // On Linux the browser often gives no MIME type, or application/octet-stream, for .flac, .opus and .m4a.
    const mimes = { '/m/a.mp3': 'audio/mpeg', '/m/b.flac': '', '/m/c.opus': 'application/octet-stream', '/m/d.m4a': '' };
    const out = sortDrop(infos, mimes);
    expect(out.audio).toEqual(['/m/a.mp3', '/m/b.flac', '/m/c.opus', '/m/d.m4a']);
    expect(out.media).toEqual([]);
    expect(out.other).toEqual([]);
  });

  it('takes as a song a file main cannot place when its MIME type says audio', () => {
    const out = sortDrop([{ path: '/m/e.aiff', kind: 'other' }], { '/m/e.aiff': 'audio/x-aiff' });
    expect(out.audio).toEqual(['/m/e.aiff']);
    expect(out.other).toEqual([]);
  });

  it('leaves unknown files without an audio MIME type as unusable', () => {
    const out = sortDrop(
      [
        { path: '/d/notes.txt', kind: 'other' },
        { path: '/d/blob', kind: 'other' },
      ],
      { '/d/notes.txt': 'text/plain', '/d/blob': '' },
    );
    expect(out.audio).toEqual([]);
    expect(out.other).toEqual(['/d/notes.txt', '/d/blob']);
  });

  it('sorts photos, videos, a folder and a project apart from the songs', () => {
    const out = sortDrop([
      { path: '/p/a.jpg', kind: 'photo' },
      { path: '/p/b.mp4', kind: 'video' },
      { path: '/p', kind: 'folder' },
      { path: '/q', kind: 'folder' },
      { path: '/f.json', kind: 'project' },
      { path: '/m/s.wav', kind: 'audio' },
      { path: '', kind: 'other' },
    ]);
    expect(out).toEqual({ audio: ['/m/s.wav'], media: ['/p/a.jpg', '/p/b.mp4'], folder: '/p', project: '/f.json', other: [] });
  });

  it('never takes a photo for a song, even on the music panel', () => {
    const out = sortDrop([{ path: '/p/a.jpg', kind: 'photo' }], { '/p/a.jpg': 'image/jpeg' });
    expect(out.audio).toEqual([]);
    expect(out.media).toEqual(['/p/a.jpg']);
  });
});

describe('drop targets on the start screen', () => {
  it('lights the music panel when the pointer is over it, even with an empty MIME type', () => {
    expect(overSongsZone(el(true))).toBe(true);
    expect(startDropTarget(el(true), [''])).toBe('songs');
    expect(startDropTarget(el(true), ['image/jpeg'])).toBe('songs');
  });

  it('lights the music panel from elsewhere only when every item says it is audio', () => {
    expect(startDropTarget(el(false), ['audio/flac', 'audio/mpeg'])).toBe('songs');
    expect(startDropTarget(el(false), ['audio/flac', 'image/jpeg'])).toBe('folder');
    expect(startDropTarget(el(false), [''])).toBe('folder');
    expect(startDropTarget(el(false), [])).toBe('folder');
    expect(startDropTarget(null, ['audio/ogg'])).toBe('songs');
    expect(overSongsZone(null)).toBe(false);
  });

  it('reads audio MIME types without minding case', () => {
    expect(isAudioMime('Audio/FLAC')).toBe(true);
    expect(isAudioMime('application/octet-stream')).toBe(false);
    expect(isAudioMime('')).toBe(false);
    expect(isAudioMime(undefined)).toBe(false);
  });
});

describe('droppedPaths', () => {
  it('keeps the MIME type of each path and skips files that are not on disk', () => {
    const files = [file('a.flac', ''), file('b.mp3', 'audio/mpeg'), file('pasted.png', 'image/png')];
    const paths: Record<string, string> = { 'a.flac': '/m/a.flac', 'b.mp3': '/m/b.mp3', 'pasted.png': '' };
    expect(droppedPaths(files, (f) => paths[f.name] ?? '')).toEqual({ paths: ['/m/a.flac', '/m/b.mp3'], mimes: { '/m/a.flac': '', '/m/b.mp3': 'audio/mpeg' } });
  });
});
