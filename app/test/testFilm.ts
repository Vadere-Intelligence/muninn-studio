// A small film for the tests.
import type { Clip, Film, Project } from '../src/lib/types';

export const clip = (id: string, more: Partial<Clip> = {}): Clip =>
  ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 3000, sourceHeight: 2000, duration: 4, fit: 'contain', transition: { name: 'fade', duration: 0.5 }, ...more }) as Clip;

export function project(clips: Clip[], more: Partial<Film> = {}): Project {
  return { name: 'P', output: { width: 1920, height: 1080 }, films: [{ id: 'f1', name: 'F', tracks: { visual: clips, audio: [] }, chapters: [], textItems: [], overlays: [], ...more }] } as unknown as Project;
}

export const clipOf = (p: Project, id: string): Clip => p.films[0]!.tracks.visual.find((c) => c.id === id)!;
