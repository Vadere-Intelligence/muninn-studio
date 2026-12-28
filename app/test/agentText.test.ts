import { FONT_CATALOG, slotPosition } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { READS } from '../src/agent/rules';
import { nameChapter } from '../src/lib/suggest';
import { addText, anchorAt, autoTextOf, newText, patchText, removeText, restyleText, setAutoText, textItems, withFont } from '../src/lib/text';
import type { TextItem } from '../src/lib/types';
import { clip, project, refusal, run } from './agentFilm';

const starts = [{ scene: 'a', seconds: 0 }, { scene: 'b', seconds: 4 }];
const place = { name: 'Luarca', region: 'Asturias' } as never;
const base = (): ReturnType<typeof project> => project([clip('a'), clip('b', { place })]);
const items = (p: ReturnType<typeof project>): TextItem[] => textItems(p.films[0]!);

describe('text.add', () => {
  it('is the text the panel adds, on a scene or at a moment, with its changes', () => {
    const p = base();
    const film = p.films[0]!;
    const onScene = newText(film, 'route-tag', { anchor: 'clip', clipId: 'b', start: 0.5 });
    expect(run('text.add', p, { template: 'route-tag', scene: 'b', starts }).project).toEqual(addText(p, onScene));
    const there = newText(film, 'big-title', anchorAt(film, new Map([['a', 0], ['b', 4]]), 5));
    const made = run('text.add', p, { template: 'big-title', at: 5, words: 'Fin', color: '#ff0000', size: 0.2, starts }).project;
    expect(items(made)[0]).toEqual({ ...there, text: 'Fin', color: '#ff0000', size: 0.2 });
    expect(items(made)[0]).toMatchObject({ clipId: 'b', start: 1 });
  });

  it.each([
    ['unknown-choice', { template: 'nothing', scene: 'a' }],
    ['one-of', { template: 'big-title' }],
    ['one-of', { template: 'big-title', scene: 'a', at: 2 }],
    ['no-scene', { template: 'big-title', scene: 'z' }],
    // there is no place in that scene to say
    ['needs-words', { template: 'route-tag', scene: 'a' }],
    ['unknown-choice', { template: 'big-title', scene: 'a', words: 'x', font: 'Comic Sans' }],
    ['no-italic', { template: 'big-title', scene: 'a', words: 'x', font: 'Oswald', italic: true }],
    ['unknown-choice', { template: 'big-title', scene: 'a', words: 'x', font: 'Bebas Neue', weight: 700 }],
    ['one-of', { template: 'big-title', scene: 'a', words: 'x', position: 'top', x: 0.5 }],
  ])('says %s for %j', (code, args) => {
    expect(refusal(() => run('text.add', base(), { ...args, starts }))).toBe(code);
  });
});

describe('text.set', () => {
  const made = run('text.add', base(), { template: 'postcard', scene: 'b', words: 'Hola', starts }).project;

  it('writes what each control writes', () => {
    const oswald = FONT_CATALOG.find((f) => f.family === 'Oswald')!;
    let expected = restyleText(made, 't001', 'minimal-line');
    expected = patchText(expected, 't001', withFont(items(expected)[0]!, oswald));
    expected = patchText(expected, 't001', { ...slotPosition(6, 1920, 1080), boxColor: '#000000', barColor: null, opacity: 0.5, animation: { ...items(expected)[0]!.animation, in: 'words', outSeconds: 1 } });
    expect(run('text.set', made, { text: 't001', template: 'minimal-line', font: 'Oswald', position: 'bottom-left', box: true, bar: false, opacity: 0.5, in: 'words', outSeconds: 1, starts }).project).toEqual(expected);
  });

  it('moves in time as the timeline does, and to another scene', () => {
    expect(items(run('text.set', made, { text: 't001', at: 6, starts }).project)[0]).toMatchObject({ clipId: 'b', start: 2 });
    expect(items(run('text.set', made, { text: 't001', scene: 'a', starts }).project)[0]).toMatchObject({ clipId: 'a', start: 0.5 });
    expect(refusal(() => run('text.set', made, { text: 't001', scene: 'a', at: 2, starts }))).toBe('one-of');
  });

  it('an automatic text is the person’s only when it changes', () => {
    const auto = patchText(addText(base(), { ...items(made)[0]!, id: 't009' }), 't009', {});
    const marked = { ...auto, films: [{ ...auto.films[0]!, textItems: [{ ...items(auto)[0]!, auto: 'chapter-caption', locked: false }] }] };
    expect(run('text.set', marked, { text: 't009', words: 'Hola', starts }).project).toBe(marked);
    expect(items(run('text.set', marked, { text: 't009', words: 'Adiós', starts }).project)[0]!.locked).toBe(true);
  });

  it('is taken away by its id', () => {
    expect(run('text.remove', made, { texts: ['t001'] }).project).toEqual(removeText(made, 't001'));
    expect(refusal(() => run('text.remove', made, { texts: ['t002'] }))).toBe('no-text');
    expect(refusal(() => run('text.set', made, { text: 't001', words: ' ', starts }))).toBe('needs-words');
  });
});

describe('a text that would never be seen', () => {
  const paired = (): ReturnType<typeof project> => project([clip('a'), clip('b', { pair: { source: '/p/r.jpg', sourceWidth: 2000, sourceHeight: 3000, fit: 'contain' } } as never)]);
  const code = (rule: string, p: ReturnType<typeof project>, args: Record<string, unknown>): string => refusal(() => run(rule, p, { starts, filmSeconds: 8, ...args }));

  it('goes over the whole scene of a diptych, not one of its photos', () => {
    const made = run('text.add', paired(), { template: 'big-title', scene: 'b#pair', words: 'Hola', starts, filmSeconds: 8 }).project;
    expect(items(made)[0]).toMatchObject({ anchor: 'clip', clipId: 'b' });
    const moved = run('text.set', made, { text: 't001', scene: 'a', starts, filmSeconds: 8 }).project;
    expect(items(run('text.set', moved, { text: 't001', scene: 'b#pair', starts, filmSeconds: 8 }).project)[0]!.clipId).toBe('b');
    expect((READS['text.view']!(made, { starts, scene: 'b#pair' }) as { texts: unknown[] }).texts).toHaveLength(1);
  });

  it('is refused outside the film', () => {
    const made = run('text.add', base(), { template: 'big-title', scene: 'b', words: 'Hola', starts, filmSeconds: 8 }).project;
    expect(code('text.add', base(), { template: 'big-title', words: 'x', at: 4000 })).toBe('outside-film');
    expect(code('text.add', base(), { template: 'big-title', words: 'x', scene: 'b', start: 4 })).toBe('outside-film');
    expect(code('text.set', made, { text: 't001', at: 8 })).toBe('outside-film');
    expect(code('text.set', made, { text: 't001', start: 900 })).toBe('outside-film');
    expect(code('text.set', made, { text: 't001', at: 7.5 })).toBe('accepted');
    // one that was outside already can still be changed
    expect(code('text.set', patchText(made, 't001', { start: 900 }), { text: 't001', words: 'Adiós' })).toBe('accepted');
  });

  it('stays on the scene of what it follows', () => {
    const made = run('text.add', base(), { template: 'big-title', scene: 'b', words: 'Hola', starts, filmSeconds: 8 }).project;
    const following = patchText(made, 't001', { track: { clipId: 'b', keyframes: [{ t: 0, x: 0.5, y: 0.5 }] } } as never);
    expect(code('text.set', following, { text: 't001', scene: 'a' })).toBe('follows-something');
    expect(code('text.set', following, { text: 't001', scene: 'b', start: 1 })).toBe('accepted');
    expect(code('text.set', following, { text: 't001', at: 6 })).toBe('accepted');
  });
});

describe('automatic texts', () => {
  it('captions and credits are switched as in the settings', () => {
    const p = base();
    const now = autoTextOf(p.films[0]!);
    const { project: next, step } = run('text.automatic', p, { captions: true, credits: { enabled: true, lines: ['Con Ana'], showMusic: false } });
    expect(next).toEqual(setAutoText(p, { chapterCaptions: true, credits: { ...now.credits, enabled: true, lines: ['Con Ana'], showMusic: false } }));
    expect(step).toEqual({ kind: 'update' });
    expect(run('text.automatic', next, { captions: true }).project).toBe(next);
    expect(refusal(() => run('text.automatic', p, { captionTemplate: 'big-title' }))).toBe('unknown-choice');
    expect(refusal(() => run('text.automatic', p, { credits: { template: 'postcard' } }))).toBe('unknown-choice');
  });

  it('a chapter is named with its caption', () => {
    const p = project([clip('a')], { chapters: [{ title: 'Luarca', time: 0 }] } as never);
    const captioned = addText(p, { ...newText(p.films[0]!, 'big-title', { anchor: 'clip', clipId: 'a', start: 0 }), auto: 'chapter-caption' });
    expect(run('text.chapter_name', captioned, { chapter: 1, title: 'La costa', firstClip: 'a' }).project).toEqual(nameChapter(captioned, 0, 'La costa', 'a'));
    expect(run('text.chapter_name', captioned, { chapter: 1, title: 'Luarca' }).project).toBe(captioned);
    expect(refusal(() => run('text.chapter_name', captioned, { chapter: 2, title: 'x' }))).toBe('no-item');
  });
});

it('words that name a place are told apart, for the engine to keep them back', () => {
  let p = run('text.add', base(), { template: 'route-tag', scene: 'b', starts }).project;
  p = run('text.add', p, { template: 'big-title', scene: 'a', words: 'Un verano', starts }).project;
  expect((READS['text.view']!(p, { starts }) as { texts: { words: unknown }[] }).texts.map((x) => x.words)).toEqual([{ namingAPlace: ['Luarca'], namesAPlace: true }, { lines: ['Un verano'] }]);
});

it('a country and a region are places too, in either language and as a code', () => {
  const told = (where: Record<string, unknown>, words: string): unknown =>
    (READS['text.view']!(run('text.add', project([clip('a', { place: { name: 'Luarca', ...where } as never })]), { template: 'big-title', scene: 'a', words, starts, filmSeconds: 4 }).project, { starts }) as { texts: { words: unknown }[] }).texts[0]!.words;
  for (const country of ['España', 'Spain', 'ES']) {
    expect(told({ country }, 'Verano en España')).toMatchObject({ namesAPlace: true });
    expect(told({ country }, 'Summer in SPAIN')).toMatchObject({ namesAPlace: true });
    // a code is not looked for as it is: those two letters are in half the words
    expect(told({ country }, 'Tres meses')).toEqual({ lines: ['Tres meses'] });
  }
  expect(told({ country: 'IT', region: 'Principality of Asturias' }, 'Asturias, siempre')).toMatchObject({ namesAPlace: true });
  expect(told({ country: 'IT' }, 'Italia')).toMatchObject({ namesAPlace: true });
});

it('the options are what text.add takes', () => {
  const o = READS['text.options']!(null, {}) as { templates: { id: string; name: string }[]; fonts: { family: string }[] };
  for (const x of o.templates) {
    expect(x.name).toBeTruthy();
    expect(refusal(() => run('text.add', base(), { template: x.id, scene: 'b', words: 'Hola', starts }))).toBe('accepted');
  }
});
