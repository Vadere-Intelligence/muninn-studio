import { describe, expect, it } from 'vitest';
import { addMark, canMarkAt, filmChapters, nextMarkTitle, offsetOf, removeMark, renameMark, sourceTimeAt } from '../src/lib/chapters';
import { splitClip } from '../src/lib/edit';
import type { Clip, Film, Project } from '../src/lib/types';

const video = (change: Partial<Clip> = {}): Clip => ({ id: 'v', kind: 'video', source: '/v.mp4', sourceWidth: 1920, sourceHeight: 1080, in: 10, duration: 60, fit: 'cover', ...change });
const project = (clip: Clip, chapters: Film['chapters'] = [{ title: 'Uno', time: 0 }]): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: [clip], audio: [] }, chapters, timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});
const at = (p: Project, start = 5): [string, number][] => filmChapters(p.films[0]!, new Map(p.films[0]!.tracks.visual.map((c) => [c.id, start]))).map((c) => [c.title, Math.round(c.time * 1000) / 1000]);

describe('chapters inside a video', () => {
  it('keeps the second of the file, whatever the speed, the direction or the ramp', () => {
    const ramp = [{ at: 0, speed: 1 }, { at: 0.4, speed: 0.3 }, { at: 1, speed: 4 }];
    for (const edit of [{}, { speed: 2 }, { reverse: true }, { speed: 0.5, reverse: true }, { ramp }, { ramp, reverse: true }]) {
      const clip = video({ video: edit });
      for (const offset of [0, 7, 31.5, 60]) {
        expect(offsetOf(clip, sourceTimeAt(clip, offset)!), JSON.stringify(edit)).toBeCloseTo(offset, 2);
      }
    }
  });

  it('has no moment outside the shown part or in a frozen video', () => {
    expect(offsetOf(video(), 9)).toBeNull();
    expect(offsetOf(video(), 71)).toBeNull();
    expect(offsetOf(video({ video: { freeze: true } }), 10)).toBeNull();
    expect(canMarkAt(video({ video: { freeze: true } }), 3)).toBe(false);
    expect(canMarkAt(video(), null)).toBe(false);
  });

  it('adds several, in order, and they are chapters of the film', () => {
    let p = addMark(project(video()), 'v', 40, 'Tarta');
    p = addMark(p, 'v', 20, 'Baile');
    expect(p.films[0]!.tracks.visual[0]!.chapterMarks).toEqual([{ time: 30, title: 'Baile' }, { time: 50, title: 'Tarta' }]);
    expect(at(p)).toEqual([['Uno', 0], ['Baile', 25], ['Tarta', 45]]);
    // too close to another one: nothing changes
    expect(addMark(p, 'v', 20.5, 'Otro')).toBe(p);
  });

  it('follows its picture when the video is trimmed, and waits when it is cut away', () => {
    const p = addMark(addMark(project(video()), 'v', 20, 'Baile'), 'v', 40, 'Tarta');
    const trimmed = { ...p, films: [{ ...p.films[0]!, tracks: { ...p.films[0]!.tracks, visual: [{ ...p.films[0]!.tracks.visual[0]!, in: 35, duration: 30 }] } }] };
    expect(at(trimmed)).toEqual([['Uno', 0], ['Tarta', 20]]);
  });

  it('takes the place of a chapter of the montage it falls on, and names the one at 0', () => {
    const p = addMark(project(video(), [{ title: 'Uno', time: 0 }, { title: 'Canción 2', time: 25.4 }]), 'v', 20, 'Baile');
    expect(at(p)).toEqual([['Uno', 0], ['Baile', 25]]);
    expect(at(addMark(project(video()), 'v', 0.5, 'Llegada'), 0)).toEqual([['Llegada', 0]]);
    expect(at(addMark(project(video(), []), 'v', 20, 'Baile'))).toEqual([['Inicio', 0], ['Baile', 25]]);
  });

  it('shows every chapter once after the scene is cut in two', () => {
    const p = addMark(addMark(project(video()), 'v', 20, 'Baile'), 'v', 40, 'Tarta');
    const cut = splitClip(p, 'v', 30)!;
    const film = cut.project.films[0]!;
    const starts = new Map([[cut.ids[0], 5], [cut.ids[1], 35]]);
    expect(filmChapters(film, starts).map((c) => [c.title, c.time])).toEqual([['Uno', 0], ['Baile', 25], ['Tarta', 45]]);
  });

  it('renames, removes and numbers', () => {
    let p = project(video());
    expect(nextMarkTitle(p.films[0]!)).toBe('Capítulo 1');
    p = addMark(p, 'v', 20, 'Capítulo 1');
    expect(nextMarkTitle(p.films[0]!)).toBe('Capítulo 2');
    expect(renameMark(p, 'v', 30, '  ')).toBe(p);
    p = renameMark(p, 'v', 30, ' Baile ');
    expect(p.films[0]!.tracks.visual[0]!.chapterMarks).toEqual([{ time: 30, title: 'Baile' }]);
    expect(removeMark(p, 'v', 30).films[0]!.tracks.visual[0]!.chapterMarks).toBeNull();
  });
});
