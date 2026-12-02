import { describe, expect, it } from 'vitest';
import { duplicateClips, pasteClips, sceneItems } from '../src/lib/edit';
import { isProjected, panoramaMove, panoramaOf, setPanorama } from '../src/lib/panorama';
import { overlayLabel } from '../src/lib/overlay';
import { EFFECT_SLIDERS } from '../src/lib/look';
import type { Clip, OverlayItem, Project, TextItem } from '../src/lib/types';

const photo = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 4000, sourceHeight: 2000, duration: 4, fit: 'cover', transition: { name: 'fade', duration: 1 }, ...extra });
const video = (id: string): Clip => ({ id, kind: 'video', source: `/v/${id}.mp4`, sourceWidth: 1920, sourceHeight: 1080, duration: 8, fit: 'cover', in: 0, transition: { name: 'fade', duration: 1 } });
const text = (id: string, clipId: string | null, extra: Partial<TextItem> = {}): TextItem => ({ id, text: id, anchor: clipId ? 'clip' : 'time', clipId, start: 1, duration: 2, ...extra }) as unknown as TextItem;
const overlay = (id: string, clipId: string | null, extra: Partial<OverlayItem> = {}): OverlayItem => ({ id, kind: 'sticker', source: 'sticker:heart', anchor: clipId ? 'clip' : 'time', clipId, start: 0.5, duration: 2, ...extra }) as unknown as OverlayItem;

function project(): Project {
  return {
    version: 1,
    name: 'x',
    seed: 1,
    style: 'soft',
    output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
    films: [
      {
        id: 'f',
        name: 'x',
        tracks: { visual: [photo('c001'), video('c002'), photo('c003')], audio: [] },
        chapters: [],
        timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
        excluded: [],
        textItems: [text('t001', 'c001'), text('t002', 'c001', { auto: 'chapter' }), text('t003', 'c003'), text('t004', null)],
        overlays: [
          overlay('o001', 'c002', { kind: 'blur', source: 'blur:soft', track: { clipId: 'c002', sourceIn: 0, keyframes: [{ t: 0, x: 0.5, y: 0.5 }], boxW: 0.1, boxH: 0.1, smoothing: 0.4, offsetX: 0, offsetY: 0 }, path: [{ t: 0, x: 0.5, y: 0.5 }] }),
          overlay('o002', 'c001'),
          overlay('o003', null),
        ],
      },
    ],
  } as unknown as Project;
}

describe('copying a scene takes its texts and overlays along', () => {
  it('finds what hangs on the scenes (not automatic texts, not what hangs on the time)', () => {
    const film = project().films[0]!;
    const items = sceneItems(film, ['c001', 'c002']);
    expect(items.texts.map((t) => t.id)).toEqual(['t001']);
    expect(items.overlays.map((o) => o.id)).toEqual(['o001', 'o002']);
  });

  it('duplicates a scene with its own copies hung on the new scene, under new ids', () => {
    const done = duplicateClips(project(), ['c001']);
    const film = done.project.films[0]!;
    expect(done.ids).toEqual(['c004']);
    const copy = film.textItems!.find((t) => t.clipId === 'c004')!;
    expect(copy.id).toBe('t005');
    expect(copy.text).toBe('t001');
    expect(film.textItems!.find((t) => t.id === 't001')!.clipId).toBe('c001');
    expect(film.overlays!.filter((o) => o.clipId === 'c004').map((o) => o.id)).toEqual(['o004']);
    // The automatic caption is not copied: it is made again by itself.
    expect(film.textItems!.filter((t) => t.auto).length).toBe(1);
  });

  it('a tracked overlay follows the object in the copy of the scene', () => {
    const done = duplicateClips(project(), ['c002']);
    const film = done.project.films[0]!;
    const copy = film.overlays!.find((o) => o.clipId === 'c004')!;
    expect(copy.kind).toBe('blur');
    expect(copy.track!.clipId).toBe('c004');
    expect(copy.path).toBeNull();
    expect(film.overlays!.find((o) => o.id === 'o001')!.track!.clipId).toBe('c002');
  });

  it('pasting what was copied earlier brings the copies of the items, wherever it goes', () => {
    const p = project();
    const film = p.films[0]!;
    const clipboard = film.tracks.visual.filter((c) => c.id === 'c003');
    const items = sceneItems(film, ['c003']);
    const done = pasteClips(p, clipboard, 'c001', items);
    const after = done.project.films[0]!;
    expect(after.tracks.visual.map((c) => c.id)).toEqual(['c001', 'c004', 'c002', 'c003']);
    expect(after.textItems!.find((t) => t.clipId === 'c004')!.text).toBe('t003');
    // Without items nothing else changes (the old behaviour).
    const plain = pasteClips(p, clipboard, 'c001');
    expect(plain.project.films[0]!.textItems).toEqual(film.textItems);
  });
});

describe('360 degree projections', () => {
  const c = photo('c001', { sourceWidth: 4096, sourceHeight: 2048 });

  it('the tiny planet needs no camera move and keeps the picture filling the frame', () => {
    expect(isProjected('planet')).toBe(true);
    expect(isProjected('unfold')).toBe(true);
    expect(isProjected('sweep')).toBe(false);
    expect(panoramaMove('planet', 4096, 2048, 1920, 1080)).toBeNull();
    const made = setPanorama({ ...project(), films: [{ ...project().films[0]!, tracks: { visual: [c], audio: [] } }] }, 'c001', 'unfold');
    const clip = made.films[0]!.tracks.visual[0]!;
    expect(clip.panorama).toBe('unfold');
    expect(clip.fit).toBe('cover');
    expect(clip.kenBurns).toBeNull();
    expect(panoramaOf(clip)).toBe('unfold');
  });
});

describe('blur and soft focus in the app', () => {
  it('names the overlays', () => {
    expect(overlayLabel(overlay('o9', null, { kind: 'blur', source: 'blur:soft' }))).toBe('Difuminado');
    expect(overlayLabel(overlay('o9', null, { kind: 'blur', source: 'blur:mosaic' }))).toBe('Mosaico');
  });

  it('the look has a soft focus slider next to the other effects', () => {
    expect(EFFECT_SLIDERS.map((s) => s.key)).toContain('blur');
  });
});
