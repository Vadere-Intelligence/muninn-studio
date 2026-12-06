import { describe, expect, it } from 'vitest';
import { musicUnderVideoOf, sceneMusicLevel, setMusicUnderVideo, setSceneMusicLevel } from '../src/lib/audio';
import type { Clip, Film, Project } from '../src/lib/types';

const clip = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'video', source: `/m/${id}.mp4`, sourceWidth: 1920, sourceHeight: 1080, duration: 4, fit: 'cover', ...extra });
const project = (film: Partial<Film> = {}, clips: Clip[] = [clip('a'), clip('b')]): Project =>
  ({ version: 1, films: [{ id: 'f', name: 'f', tracks: { visual: clips, audio: [] }, chapters: [], timing: {}, excluded: [], ...film }] }) as unknown as Project;

describe('music during videos', () => {
  it('is unchanged by default, so old projects sound as before', () => {
    const p = project();
    expect(musicUnderVideoOf(p.films[0]!)).toBe(1);
    expect(sceneMusicLevel(p.films[0]!, p.films[0]!.tracks.visual[0]!)).toBe(1);
  });

  it('sets the film level between 0 and 100 %', () => {
    expect(setMusicUnderVideo(project(), 0.3).films[0]!.musicUnderVideo).toBe(0.3);
    expect(setMusicUnderVideo(project(), 0).films[0]!.musicUnderVideo).toBe(0);
    expect(setMusicUnderVideo(project(), 7).films[0]!.musicUnderVideo).toBe(1);
    expect(setMusicUnderVideo(project(), -1).films[0]!.musicUnderVideo).toBe(0);
  });

  it('a scene inherits the film level until it gets its own, and 0 is a real value', () => {
    const p = project({ musicUnderVideo: 0.4 });
    const film = p.films[0]!;
    expect(sceneMusicLevel(film, film.tracks.visual[0]!)).toBe(0.4);
    const own = setSceneMusicLevel(p, 'a', 0);
    expect(sceneMusicLevel(own.films[0]!, own.films[0]!.tracks.visual[0]!)).toBe(0);
    expect(sceneMusicLevel(own.films[0]!, own.films[0]!.tracks.visual[1]!)).toBe(0.4);
  });

  it('going back to "as in the film" removes the field instead of leaving a value', () => {
    const own = setSceneMusicLevel(project(), 'a', 0.6);
    const back = setSceneMusicLevel(own, 'a', null);
    expect('musicUnderVideo' in back.films[0]!.tracks.visual[0]!).toBe(false);
    expect(own.films[0]!.tracks.visual[0]!.musicUnderVideo).toBe(0.6);
  });
});
