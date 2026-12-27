// @vitest-environment happy-dom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { makeSection } from '../src/lib/sectionJob';
import type { NewProjectRequest, Project, Song } from '../src/lib/types';
import { fakeBridge } from './fakeBridge';

const song = (file: string, duration: number): Song => ({ file, in: 0, duration });
const doc = (id: string, songs: Song[]): Project =>
  ({ version: 1, name: id, output: { width: 1920, height: 1080 }, films: [{ id, name: id, tracks: { visual: [], audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 0, songs }] }, chapters: [], excluded: [] }] }) as unknown as Project;

afterEach(() => vi.unstubAllGlobals());

describe('a new section that lasts as long as its music', () => {
  it('gets every song back as new music, with the film fitted to it: a later edit must not cut them again', async () => {
    const updates: Record<string, unknown>[] = [];
    fakeBridge({
      call: async (method: string, params: Record<string, unknown>) => {
        switch (method) {
          case 'project.open':
            return { project: doc('uno', []) };
          case 'project.new':
            return { project: doc('dos', [song('/a.mp3', 60)]) };
          case 'media.songs':
            return { songs: (params.files as string[]).map((file) => ({ file, duration: 200 })) };
          case 'project.update':
            updates.push(params);
            return { project: params.project };
          case 'project.sections':
            return { sections: [] };
          default:
            return {};
        }
      },
    });
    await makeSection('/film.muninn', { film: { mediaFolder: '/fotos', songs: ['/a.mp3', '/b.mp3'], fillMusic: true } as unknown as NewProjectRequest }, () => undefined).promise;
    expect(updates).toHaveLength(1);
    expect(updates[0]).toMatchObject({ newMusic: true, fitNow: true });
    const songs = (updates[0]!.project as Project).films[0]!.tracks.audio[0]!.songs;
    expect(songs.map((s) => [s.file, s.duration])).toEqual([['/a.mp3', 200], ['/b.mp3', 200]]);
  });
});
