import { describe, expect, it } from 'vitest';
import type { Look } from 'muninn-renderer';
import { applyLookChange } from '../src/lib/look';
import { copySettings, pasteSettings } from '../src/lib/pasteSettings';
import type { Clip, Project } from '../src/lib/types';

const raster = (tag: string) => ({ width: 2, height: 1, data: tag });
const photo = (id: string, look?: Look): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 4000, sourceHeight: 3000, duration: 4, fit: 'cover', look });
const project = (clips: Clip[]): Project =>
  ({
    version: 1,
    name: 'x',
    seed: 1,
    style: 'soft',
    output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
    films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
  }) as unknown as Project;
const lookOf = (p: Project, id: string): Look | null | undefined => p.films[0]!.tracks.visual.find((c) => c.id === id)?.look;

const spot = { x: 0.1, y: 0.1, r: 0.05 } as unknown as NonNullable<Look['spots']>[number];
const first: Look = {
  exposure: 0.1,
  spots: [spot],
  portrait: { enabled: true, amount: 0.5, faces: [0] },
  perspective: { vertical: 0.4 },
  backgroundBlur: { enabled: true, raster: raster('A') },
  redEye: [{ x: 0.5, y: 0.5, r: 0.01 }] as Look['redEye'],
  masks: [
    { id: 'm1', kind: 'subject', raster: raster('A'), adjust: { exposure: 0.3 } },
    { id: 'm2', kind: 'linear', x0: 0, y0: 0, x1: 0, y1: 1, adjust: { exposure: 0.1 } },
  ],
};

describe('multi-selection edits keep each photo\'s own picture data', () => {
  const own: Look = { exposure: -0.2, spots: [{ ...(spot as object), x: 0.9 } as unknown as typeof spot], backgroundBlur: { enabled: true, raster: raster('B') }, masks: [{ id: 'b1', kind: 'sky', raster: raster('B') }] };

  it('applies only the changed field', () => {
    const out = applyLookChange(own, first, { ...first, exposure: 0.5 });
    expect(out?.exposure).toBe(0.5);
    expect(out?.spots).toEqual(own.spots);
    expect(out?.backgroundBlur).toEqual(own.backgroundBlur);
    expect(out?.masks?.map((m) => m.raster)).toEqual([raster('B')]);
    expect(out?.portrait).toBeUndefined();
    expect(out?.perspective).toBeUndefined();
  });

  it('never copies the first photo\'s per-picture data, even when it is what changed', () => {
    const next: Look = { ...first, spots: [spot, spot], portrait: { enabled: true, faces: [1] }, backgroundBlur: { enabled: true, raster: raster('Z') }, redEye: [] };
    const out = applyLookChange(own, first, next);
    expect(out?.spots).toEqual(own.spots);
    expect(out?.backgroundBlur).toEqual(own.backgroundBlur);
    expect(out?.portrait).toBeUndefined();
    expect(out?.redEye).toBeUndefined();
  });

  it('merges shape masks and keeps the AI selections of the target', () => {
    const next: Look = { ...first, masks: [first.masks![0]!, { id: 'm3', kind: 'radial', cx: 0.5, cy: 0.5 }] };
    const out = applyLookChange(own, first, next);
    expect(out?.masks?.map((m) => m.id)).toEqual(['m3', 'b1']);
  });

  it('passes on a clear', () => {
    const out = applyLookChange(own, first, { exposure: 0.1 });
    expect(out?.spots).toBeUndefined();
    expect(out?.backgroundBlur).toBeUndefined();
  });
});

describe('Pegar ajustes does not carry one picture\'s data', () => {
  const targetLook: Look = { masks: [{ id: 'own', kind: 'subject', raster: raster('T') }], portrait: { enabled: true, faces: [2] } };

  it('leaves out AI selections and the face choice, and keeps the target\'s own', () => {
    const snap = copySettings(photo('s', first));
    expect(JSON.stringify(snap)).not.toContain('"raster"');
    const r = pasteSettings(project([photo('s', first), photo('t', targetLook)]), ['t'], snap, ['look', 'effects']);
    const t = lookOf(r.project, 't')!;
    expect(t.masks?.map((m) => m.id)).toEqual(['m2', 'own']);
    expect(t.masks?.find((m) => m.id === 'own')?.raster).toEqual(raster('T'));
    expect(t.portrait?.faces).toEqual([2]);
    expect(t.spots).toBeUndefined();
  });

  it('gives a target without a portrait all faces', () => {
    const snap = copySettings(photo('s', first));
    const r = pasteSettings(project([photo('s', first), photo('t')]), ['t'], snap, ['effects']);
    expect(lookOf(r.project, 't')?.portrait?.faces ?? null).toBeNull();
    expect(lookOf(r.project, 't')?.portrait?.enabled).toBe(true);
  });

  it('never carries the chosen face positions, and keeps the target\'s own', () => {
    const source: Look = { portrait: { enabled: true, amount: 0.5, centers: [{ x: 0.2, y: 0.3 }] } };
    const snap = copySettings(photo('s', source));
    expect(JSON.stringify(snap)).not.toContain('"x":0.2');
    const own: Look = { portrait: { enabled: true, centers: [{ x: 0.7, y: 0.4 }] } };
    const r = pasteSettings(project([photo('s', source), photo('t', own), photo('u')]), ['t', 'u'], snap, ['effects']);
    expect(lookOf(r.project, 't')?.portrait?.centers).toEqual([{ x: 0.7, y: 0.4 }]);
    expect(lookOf(r.project, 'u')?.portrait?.centers ?? null).toBeNull();
  });
});
