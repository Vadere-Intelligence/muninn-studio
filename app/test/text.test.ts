import { describe, expect, it } from 'vitest';
import { addText, anchorAt, itemFromTemplate, nextTextId, patchText, removeText, restyle, setAutoText, setMapSettings, TEMPLATES, TEMPLATE_GROUPS, textItems } from '../src/lib/text';
import { pushHistory, startHistory, undoHistory } from '../src/lib/edit';
import type { Clip, Project } from '../src/lib/types';

const clip = (id: string): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 1, sourceHeight: 1, duration: 4, fit: 'cover' });
const project = (): Project => ({
  version: 1, name: 'x', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: [clip('a'), clip('b'), clip('c')], audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});

describe('text templates in the app', () => {
  it('has the same catalogue as the server: about twenty, in groups', () => {
    expect(TEMPLATES.length).toBeGreaterThanOrEqual(20);
    expect(TEMPLATE_GROUPS).toEqual(expect.arrayContaining(['Viaje', 'Familia', 'Celebración', 'Minimal', 'Cine']));
  });
  it('builds an item with the look of the template and the given anchor', () => {
    const item = itemFromTemplate('postcard', 't001', { anchor: 'clip', clipId: 'b', start: 0.5 });
    expect(item.font).toBe('Caveat');
    expect(item.clipId).toBe('b');
    expect(item.animation.in).toBe('typewriter');
    expect(item.animation.emphasis).toBe('none');
    expect(item.template).toBe('postcard');
  });
  it('restyles without losing the text, the timing or the link to the scene', () => {
    const a = itemFromTemplate('postcard', 't1', { anchor: 'clip', clipId: 'b', start: 1 }, 'Mío');
    const b = restyle({ ...a, duration: 9 }, 'big-title');
    expect(b.text).toBe('Mío');
    expect(b.duration).toBe(9);
    expect(b.clipId).toBe('b');
    expect(b.font).toBe('Bebas Neue');
  });
});

describe('editing text items', () => {
  const item = itemFromTemplate('subtitle', 't001', { anchor: 'time', clipId: null, start: 2 });
  it('adds, changes and removes, with undo', () => {
    let h = startHistory(project());
    h = pushHistory(h, addText(h.present, item));
    expect(textItems(h.present.films[0]!)).toHaveLength(1);
    h = pushHistory(h, patchText(h.present, 't001', { x: 0.2 }));
    expect(textItems(h.present.films[0]!)[0]?.x).toBe(0.2);
    h = pushHistory(h, removeText(h.present, 't001'));
    expect(textItems(h.present.films[0]!)).toHaveLength(0);
    h = undoHistory(h);
    expect(textItems(h.present.films[0]!)).toHaveLength(1);
  });
  it('an automatic item the user edits becomes theirs, so refreshing keeps it', () => {
    const auto = { ...item, auto: 'chapter-caption', locked: false };
    const p = patchText(addText(project(), auto), 't001', { text: 'Otro' });
    expect(textItems(p.films[0]!)[0]?.locked).toBe(true);
  });
  it('picks free ids', () => {
    expect(nextTextId([{ ...item, id: 't001' }, { ...item, id: 't003' }])).toBe('t002');
  });
});

describe('where a new text goes', () => {
  const film = project().films[0]!;
  const starts = new Map([['a', 0], ['b', 4], ['c', 8]]);
  it('hangs on the scene under the playhead, a bit after it starts', () => {
    expect(anchorAt(film, starts, 5.26)).toEqual({ anchor: 'clip', clipId: 'b', start: 1.3 });
    expect(anchorAt(film, starts, 0)).toEqual({ anchor: 'clip', clipId: 'a', start: 0 });
  });
});

describe('film settings', () => {
  it('switches the automatic text and the map on keeping the other fields', () => {
    let p = setAutoText(project(), { chapterCaptions: true });
    p = setAutoText(p, { credits: { enabled: true, template: 'credits-end', closing: 'Fin', showMusic: true, lines: [], duration: 0 } });
    const film = p.films[0]!;
    expect(film.autoText?.chapterCaptions).toBe(true);
    expect(film.autoText?.captionTemplate).toBe('lower-third-classic');
    expect(film.autoText?.credits.enabled).toBe(true);
    const m = setMapSettings(p, { mode: 'auto' });
    expect(m.films[0]?.map).toEqual({ mode: 'auto', style: 'classic', transport: 'car', onlineTiles: false });
  });
});
