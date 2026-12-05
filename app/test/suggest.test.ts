import { describe, expect, it } from 'vitest';
import { chapterOfClip, setChapterTitle, shownSoFar, type SuggestReply } from '../src/lib/suggest';
import type { Project } from '../src/lib/types';

const project = (): Project =>
  ({
    version: 1,
    name: 'x',
    seed: 1,
    style: 'soft',
    output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
    films: [
      {
        id: 'f',
        name: 'x',
        tracks: { visual: [], audio: [] },
        chapters: [
          { title: 'Inicio', time: 0 },
          { title: 'Dos', time: 10 },
        ],
        timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
        excluded: [],
      },
    ],
  }) as unknown as Project;

describe('suggestions', () => {
  it('names a chapter and trims the name', () => {
    const next = setChapterTitle(project(), 1, '  Sábado en Gijón ');
    expect(next.films[0]!.chapters.map((c) => c.title)).toEqual(['Inicio', 'Sábado en Gijón']);
    expect(next.films[0]!.chapters[1]!.time).toBe(10);
  });

  it('leaves the film alone for an empty name or a chapter that does not exist', () => {
    const p = project();
    expect(setChapterTitle(p, 0, '   ')).toBe(p);
    expect(setChapterTitle(p, 5, 'Algo')).toBe(p);
  });

  it('finds the chapter that holds a clip', () => {
    const reply: SuggestReply = {
      kind: 'chapter',
      described: false,
      modelMissing: true,
      chapters: [
        { index: 0, time: 0, title: 'Inicio', clipIds: ['a', 'b'], options: [{ text: 'Playa', template: 'topic-beach' }] },
        { index: 1, time: 10, title: 'Dos', clipIds: ['c'], options: [{ text: 'Atardecer', template: 'topic-sunset' }] },
      ],
    };
    expect(chapterOfClip(reply, 'c')?.options[0]?.text).toBe('Atardecer');
    expect(chapterOfClip(reply, 'zzz')).toBeUndefined();
  });

  it('remembers what was shown without repeats', () => {
    const first = shownSoFar([], [{ text: 'A', template: 't' }, { text: 'B', template: 't' }]);
    expect(shownSoFar(first, [{ text: 'B', template: 't' }, { text: 'C', template: 't' }])).toEqual(['A', 'B', 'C']);
  });
});
