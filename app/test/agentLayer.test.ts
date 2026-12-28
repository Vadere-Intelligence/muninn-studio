import { COLLAGE_TEMPLATES, PARTICLE_STYLES, STICKER_CATALOG, type CollageSpec } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { patchCollage, withTemplate } from '../src/lib/collage';
import { holdLength } from '../src/lib/edit';
import { addOverlay, anchorTo, asLogo, blurShape, fadeFrom, fadeSide, particlesOf, patchMotion, patchOverlay, removeColour, removeOverlay, reorderOverlay, shapeOf, splitPlacement, startMovement, wholeFilm, wholeScene } from '../src/lib/overlay';
import { READS } from '../src/agent/rules';
import type { OverlayItem, Project } from '../src/lib/types';
import { clip, project, refusal, run } from './agentFilm';

const layer = (id: string, kind: OverlayItem['kind'] = 'photo', more: Partial<OverlayItem> = {}): OverlayItem =>
  ({
    id, kind, source: { photo: '/p/x.jpg', video: '/p/x.mp4', sticker: 'sticker:heart', blur: 'blur:soft', particles: 'particles:snow' }[kind], sourceWidth: 400, sourceHeight: 300, in: 0, hdr: false,
    anchor: 'clip', clipId: 'a', start: 1, duration: 3, x: 0.3, y: 0.4, width: 0.3, aspect: 0, rotation: 5, opacity: 1, fit: 'cover', focusX: 0.5, focusY: 0.5, zoom: 1, radius: 0, border: 0, borderColor: '#ffffff', shadow: 0.2, blend: 'normal',
    mask: { shape: 'none', feather: 0, gradient: null }, key: { mode: 'none', color: '#00ff00', tolerance: 0.2, softness: 0.1, spill: 0.5, invert: false }, animation: { in: 'fade', inSeconds: 0.5, out: 'fade', outSeconds: 0.5, emphasis: 'none' }, ...more,
  }) as OverlayItem;

const starts = [{ scene: 'a', seconds: 0 }, { scene: 'b', seconds: 3.5 }];
const clipStarts = new Map(starts.map((s) => [s.scene, s.seconds]));
const film = (...items: OverlayItem[]): Project => project([clip('a'), clip('b')], { overlays: items });
const set = (p: Project, args: Record<string, unknown>, id = 'o001'): Project => run('layer.set', p, { layer: id, starts, filmSeconds: 7.5, ...args }).project;
const only = (p: Project, id = 'o001'): OverlayItem => p.films[0]!.overlays!.find((o) => o.id === id)!;
const code = (p: Project, args: Record<string, unknown>): string => refusal(() => set(p, args));

describe('layer.set', () => {
  const p = film(layer('o001'));
  const o = only(p);
  const panel = (change: Partial<OverlayItem>): Project => patchOverlay(p, 'o001', change);

  it('writes what each control of the panel writes', () => {
    expect(set(p, { size: 0.5, x: 0.6, rotation: -20, opacity: 0.5, zoom: 2, fit: 'contain', blend: 'screen', whiteBorder: true, shadow: 0.6 })).toEqual(panel({ width: 0.5, x: 0.6, rotation: -20, opacity: 0.5, zoom: 2, fit: 'contain', blend: 'screen', border: 0.005, shadow: 0.6 }));
    expect(set(p, { split: 'left' })).toEqual(panel(splitPlacement('left', p.output)));
    expect(set(p, { shape: 'heart' })).toEqual(panel(shapeOf(o, 'heart')));
    expect(set(p, { logo: true })).toEqual(panel(asLogo(o, 7.5)));
    const keyed = panel(removeColour(o, 'green'));
    expect(set(p, { removeColor: 'green', colorTolerance: 0.7 })).toEqual(patchOverlay(keyed, 'o001', { key: { ...only(keyed).key, tolerance: 0.7 } }));
    const faded = panel(fadeSide(o, true));
    expect(set(p, { fadeSide: true, fadeFrom: 0.9 })).toEqual(patchOverlay(faded, 'o001', fadeFrom(only(faded), 0.9)));
    const moving = panel(startMovement(o));
    expect(set(p, { moveTo: { x: 0.9 } })).toEqual(patchOverlay(moving, 'o001', { motion: patchMotion(only(moving), { x: 0.9 }) }));
    expect(set(moving, { still: true })).toEqual(panel({ motion: null }));
    expect(set(p, { in: 'pop', outSeconds: 1 })).toEqual(panel({ animation: { ...o.animation, in: 'pop', outSeconds: 1 } }));
  });

  it('puts it in another moment', () => {
    expect(set(p, { wholeFilm: true })).toEqual(panel(wholeFilm(7.5)));
    expect(set(p, { wholeScene: true })).toEqual(panel(wholeScene(p.films[0]!, 'a')));
    expect(set(p, { at: 1 })).toEqual(panel(anchorTo(o, 'time', clipStarts)));
    expect(only(set(p, { scene: 'b', start: 0.5, seconds: 2 }))).toMatchObject({ anchor: 'clip', clipId: 'b', start: 0.5, duration: 2 });
    expect(code(film(layer('o001', 'photo', { anchor: 'time', clipId: null })), { start: 2 })).toBe('not-on-a-scene');
    expect(code(p, { at: 2, start: 1 })).toBe('one-of');
    expect(code(p, { wholeFilm: true, seconds: 3 })).toBe('one-of');
  });

  it('blurs and particles have their own controls', () => {
    const blur = film(layer('o001', 'blur'));
    expect(set(blur, { blurStyle: 'mosaic', strength: 0.9, shape: 'circle' })).toEqual(patchOverlay(patchOverlay(blur, 'o001', blurShape(only(blur), 'circle')), 'o001', { source: 'blur:mosaic', strength: 0.9 }));
    const snow = film(layer('o001', 'particles', { particles: { style: 'snow', density: 0.5, speed: 1, size: 1, color: '#ffffff', seed: 3 } }));
    const rain = PARTICLE_STYLES.find((s) => s.id === 'rain')!;
    const app = particlesOf(only(snow).particles!, rain);
    expect(only(set(snow, { particles: { style: 'rain', speed: 2, reshuffle: true } }))).toEqual({ ...only(snow), ...app, particles: { ...app.particles, speed: 2, seed: 4 } });
    expect(code(snow, { size: 0.4 })).toBe('not-for-this-layer');
    expect(code(snow, { particles: { style: 'ash' } })).toBe('unknown-choice');
    expect(code(blur, { opacity: 0.4 })).toBe('not-for-this-layer');
    expect(code(blur, { shape: 'heart' })).toBe('unknown-choice');
    expect(code(film(layer('o001', 'sticker')), { split: 'left' })).toBe('not-for-this-layer');
  });

  it('is refused outside the film, or away from what it follows', () => {
    const add = (args: Record<string, unknown>, item: OverlayItem): string => refusal(() => run('layer.add', film(), { item, starts, filmSeconds: 7.5, ...args }));
    expect(add({ at: 9999 }, layer('o001', 'photo', { anchor: 'time', clipId: null, start: 9999 }))).toBe('outside-film');
    expect(add({ scene: 'b', start: 5 }, layer('o001', 'photo', { clipId: 'b', start: 5 }))).toBe('outside-film');
    expect(code(p, { at: 9999 })).toBe('outside-film');
    expect(code(p, { scene: 'b', start: 4 })).toBe('outside-film');
    expect(code(p, { at: 7 })).toBe('accepted');
    const following = film(layer('o001', 'photo', { track: { clipId: 'a', keyframes: [{ t: 0 }] } } as never));
    expect(code(following, { scene: 'b' })).toBe('follows-something');
    expect(code(following, { at: 5 })).toBe('follows-something');
    expect(code(following, { wholeFilm: true })).toBe('follows-something');
    expect(code(following, { scene: 'a', start: 1, seconds: 2 })).toBe('accepted');
    expect(code(following, { size: 0.5 })).toBe('accepted');
  });

  it('says what is missing, and leaves a film that is so already', () => {
    expect(set(p, { size: 0.3, shape: 'none', at: undefined })).toBe(p);
    expect(code(p, { colorSpill: 0.2 })).toBe('nothing-to-adjust');
    expect(code(p, { fadeAngle: 90 })).toBe('nothing-to-adjust');
    expect(code(p, { shape: 'circle', corners: 0.2 })).toBe('nothing-to-adjust');
    expect(code(p, { volume: 1 })).toBe('not-for-this-layer');
    expect(code(film(layer('o001', 'video')), { volume: 1 })).toBe('no-layer-sound');
    expect(code(p, { moveTo: { x: 1 }, still: true })).toBe('one-of');
    expect(code(film(layer('o001', 'photo', { track: { clipId: 'a', keyframes: [{ t: 0 }] } } as never)), { x: 0.1 })).toBe('follows-something');
    expect(refusal(() => run('layer.set', p, { layer: 'o009' }))).toBe('no-layer');
  });
});

it('a new layer comes from the engine, and a blur is for its whole scene', () => {
  const p = film();
  const add = (item: OverlayItem, args: Record<string, unknown> = {}): Project => run('layer.add', p, { item, scene: 'a', starts, filmSeconds: 7.5, ...args }).project;
  expect(add(layer('o001'), { size: 0.4 })).toEqual(patchOverlay(addOverlay(p, layer('o001')), 'o001', { width: 0.4 }));
  const blur = layer('o001', 'blur', { role: 'blur', start: 0 });
  expect(add(blur)).toEqual(addOverlay(p, { ...blur, ...wholeScene(p.films[0]!, 'a') }));
  expect(only(add({ ...blur, start: 1 }, { start: 1 }))).toMatchObject({ start: 1, duration: 3 });
});

it('layers change places, go, and give way to those of the faces', () => {
  const p = film(layer('o001'), layer('o002'), layer('o003'));
  const order = (id: string, to: string): Project => run('layer.order', p, { layer: id, to }).project;
  expect(order('o001', 'forward')).toEqual(reorderOverlay(p, 'o001', 1));
  expect(order('o001', 'front')).toEqual(reorderOverlay(reorderOverlay(p, 'o001', 1), 'o001', 1));
  expect(order('o001', 'back')).toBe(p);
  expect(run('layer.remove', p, { layers: ['o001', 'o003'] }).project).toEqual(removeOverlay(removeOverlay(p, 'o001'), 'o003'));
  expect(refusal(() => run('layer.remove', p, { layers: ['o001', 'o004'] }))).toBe('no-layer');
  const items = [layer('o004', 'blur'), layer('o005', 'blur')];
  expect(run('layer.blur_faces', p, { instead: 'o002', items }).project).toEqual(addOverlay(addOverlay(removeOverlay(p, 'o002'), items[0]!), items[1]!));
});

it('a collage changes as in its panel', () => {
  const cells = ['1', '2'].map((n) => ({ source: `/p/${n}.jpg`, sourceWidth: 3, sourceHeight: 2, focusX: 0.5, focusY: 0.5 }));
  const spec: CollageSpec = { template: COLLAGE_TEMPLATES[0]!.id, cells, gap: 0.01, radius: 0, background: 'blur', entrance: 'pop', stagger: 0.2, motion: 1 };
  const p = project([clip('k', { kind: 'collage', collage: spec, source: '' }), clip('b')]);
  const other = COLLAGE_TEMPLATES.find((t) => t.count === 4)!.id;
  expect(run('layer.collage_set', p, { scene: 'k', template: other, gap: 0.02, corners: 0.1, background: 'dark' }).project).toEqual(patchCollage(p, 'k', { ...withTemplate(spec, other), gap: 0.02, radius: 0.1, background: '#101418' }));
  expect(run('layer.collage_set', p, { scene: 'k', gap: 0.01, template: spec.template }).project).toBe(p);
  expect(run('layer.collage_set', p, { scene: 'k', seconds: 8 })).toEqual({ project: holdLength(p, 'k', 8), step: { kind: 'update', options: { durations: { k: 8 } } } });
  expect(refusal(() => run('layer.collage_set', p, { scene: 'b', gap: 0 }))).toBe('collage-only');
  expect(refusal(() => run('layer.collage_set', p, { scene: 'k', template: 'x' }))).toBe('unknown-choice');
  expect(READS['layer.view']!(p, { starts })).toMatchObject({ collages: [{ scene: 'k', files: ['1.jpg', '2.jpg'], background: 'blur' }] });
});

it('the options are what the actions take, and the view says the layers in their names', () => {
  const o = READS['layer.options']!(null, {}) as { stickers: { id: string; name: string }[]; particles: unknown[]; collages: { photos: number }[] };
  expect(o.stickers).toHaveLength(STICKER_CATALOG.length);
  expect(o.stickers.every((s) => s.name)).toBe(true);
  expect(o.particles).toHaveLength(8);
  const view = READS['layer.view']!(film(layer('o001', 'photo', { source: '/home/ana/x.jpg' }), layer('o002', 'sticker')), { starts, filmSeconds: 7.5 });
  expect(view).toMatchObject({ layers: [{ layer: 'o001', height: 1, file: 'x.jpg', scene: 'a', atFilmSecond: 1, removeColor: 'none' }, { layer: 'o002', sticker: 'heart', idle: 'none' }] });
  expect(JSON.stringify(view)).not.toContain('/home');
});
