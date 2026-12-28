// What each control of the editor's panels writes, now that the agent uses the same rules.
import type { CollageSpec, MapSpec } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { patchCollage, withTemplate } from '../src/lib/collage';
import { aspectCrop, chooseColorize, chooseEffect, chooseFilter, chooseFrame, chooseLeak, chooseRestore, clearLook, cropOrWhole, removeLut, turnPicture } from '../src/lib/lookChoices';
import { addableStops, changeMap, withLeg, withStops } from '../src/lib/mapEdit';
import { anchorTo, asLogo, blurOnTrack, blurShape, fadeFrom, fadeSide, particlesOf, removeColour, shapeOf, startMovement, wholeFilm, wholeScene, type OverlayItem } from '../src/lib/overlay';
import { holdLength } from '../src/lib/edit';
import { withoutManual, DEFAULT_FACE_BLUR } from '../src/lib/faceBlur';
import { nameChapter } from '../src/lib/suggest';
import { addText, newText, restyleText, textItems, withFont } from '../src/lib/text';
import { pinnedTo } from '../src/lib/track';
import type { Clip, Film, Project, TextItem } from '../src/lib/types';
import { rampChange, speedChange } from '../src/lib/video';
import { DEFAULT_GROW, newRemoval } from '../src/lib/videoErase';

const clip = (id: string, more: Partial<Clip> = {}): Clip => ({ id, kind: 'video', source: `/v/${id}.mp4`, sourceWidth: 1920, sourceHeight: 1080, duration: 5, fit: 'contain', ...more }) as Clip;
const film = (clips: Clip[], more: Partial<Film> = {}): Film => ({ id: 'f1', name: 'F', tracks: { visual: clips, audio: [] }, chapters: [], ...more }) as unknown as Film;
const project = (f: Film): Project => ({ name: 'P', output: { width: 1920, height: 1080 }, films: [f] }) as unknown as Project;

describe('choices of the look', () => {
  it('«none» in a scene hides the one of the film, and in the film there is nothing to hide', () => {
    expect(chooseFilter({ preset: 'cine', intensity: 0.5 }, null, 'clip')).toEqual({ preset: 'none', intensity: null });
    expect(chooseFilter(null, null, 'film')).toEqual({ preset: null, intensity: null });
    expect(chooseLeak(null, null, 'clip')).toEqual({ leak: 'none' });
    expect(chooseEffect(null, 'film')).toEqual({ fx: null, fxAmount: null });
    expect(removeLut('clip')).toEqual({ lut: '', lutIntensity: null });
    expect(removeLut('film')).toEqual({ lut: null, lutIntensity: null });
  });

  it('another choice keeps the strength, the colour and the size there were', () => {
    expect(chooseFilter({ preset: 'cine', intensity: 0.5 }, 'retro', 'clip')).toEqual({ preset: 'retro', intensity: 0.5 });
    expect(chooseLeak({ leakAmount: 0.3 }, 'warm', 'clip')).toEqual({ leak: 'warm', leakAmount: 0.3 });
    expect(chooseLeak(null, 'warm', 'clip')).toEqual({ leak: 'warm', leakAmount: 0.6 });
    expect(chooseFrame({ frame: { style: 'thin', color: '#111111', size: 0.2 } }, 'white')).toEqual({ frame: { style: 'white', color: '#111111', size: 0.2 } });
    expect(chooseFrame({ frame: { style: 'thin' } }, 'none')).toEqual({ frame: null });
    expect(chooseRestore({ restoreAmount: 0.4 }, 'old')).toEqual({ restore: 'old', restoreAmount: 0.4 });
    expect(chooseColorize({ colorizeAmount: 0.4 }, false)).toEqual({ colorize: null, colorizeAmount: null });
  });

  it('a turn forgets the crop, and a crop of almost everything is none', () => {
    expect(turnPicture({ rotate: 270 }, 180)).toEqual({ rotate: 90, crop: null });
    expect(cropOrWhole({ x: 0, y: 0, w: 0.98, h: 0.99 })).toBeNull();
    expect(cropOrWhole({ x: 0, y: 0, w: 0.98, h: 0.9 })).not.toBeNull();
    expect(aspectCrop(1, 2)).toEqual({ x: 0.25, y: 0, w: 0.5, h: 1 });
    expect(clearLook({ exposure: 1, preset: 'cine' })).toEqual({ exposure: null, preset: null });
  });
});

describe('speed of a video', () => {
  it('the length follows the speed and ends with the file', () => {
    const c = clip('a', { in: 1 });
    const half = speedChange(c, 0.5, 4, 100);
    expect(half.durations).toEqual({ a: 8 });
    const after = half.change(project(film([c]))).films[0]!.tracks.visual[0]!;
    expect(after).toMatchObject({ durationLocked: true, duration: 9, video: { speed: 0.5 } });
    expect(speedChange(c, 0.5, 4, 5).durations.a).toBeLessThanOrEqual(8);
  });

  it('a ramp goes by its mean speed, and without it by the plain one', () => {
    const c = clip('a');
    const ramped = rampChange(c, [{ at: 0, speed: 2 }, { at: 1, speed: 2 }], 4, 100);
    expect(ramped.durations.a).toBeCloseTo(2);
    const back = rampChange(ramped.change(project(film([c]))).films[0]!.tracks.visual[0]!, null, 2, 100);
    expect(back.durations.a).toBeCloseTo(4);
  });
});

describe('maps', () => {
  const stop = (label: string, lat: number): MapSpec['stops'][number] => ({ id: label, label, lat, lon: 0 });
  const spec = { stops: [stop('a', 1), stop('b', 2), stop('c', 3)], transport: 'plane', vehicles: null, auto: true } as unknown as MapSpec;

  it('the places are numbered again and each leg keeps its vehicle', () => {
    const leg = withLeg(spec, 1, 'train');
    expect(leg).toEqual({ vehicles: [null, 'train'] });
    const fewer = withStops({ ...spec, ...leg }, [spec.stops[2]!, spec.stops[0]!]);
    expect(fewer.stops!.map((s) => `${s.id} ${s.label}`)).toEqual(['s1 c', 's2 a']);
    expect(fewer.vehicles).toBeNull();
    expect(withLeg({ ...spec, ...leg }, 1, null)).toEqual({ vehicles: null });
  });

  it('a map that is changed is no longer refreshed by Muninn', () => {
    const changed = changeMap(project(film([clip('m', { kind: 'map', map: spec })])), 'm', { title: 'Trip' });
    expect(changed.films[0]!.tracks.visual[0]!.map).toMatchObject({ title: 'Trip', auto: false });
    expect(addableStops(spec, [stop('near', 1.1), stop('far', 9)]).map((s) => s.label)).toEqual(['far']);
  });
});

describe('layers', () => {
  const item = { id: 'o1', kind: 'image', source: '/a.jpg', role: 'pip', anchor: 'clip', clipId: 'b', start: 1, duration: 3, x: 0.7, y: 0.5, width: 0.3, rotation: 0, aspect: 0, radius: 0, border: 0.005, shadow: 0.6, key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.1, spill: 0.5, invert: false }, mask: { shape: 'none', feather: 0, gradient: null }, animation: { in: 'pop', out: 'pop', emphasis: 'float', inSeconds: 0.5, outSeconds: 0.5 }, motion: null } as unknown as OverlayItem;
  const starts = new Map([['a', 0], ['b', 5], ['c', 10]]);

  it('hangs on a scene or on a time and starts at the same moment', () => {
    const time = anchorTo(item, 'time', starts);
    expect(time).toEqual({ anchor: 'time', clipId: null, start: 6 });
    expect(anchorTo({ ...item, ...time }, 'clip', starts)).toEqual({ anchor: 'clip', clipId: 'b', start: 1 });
    expect(anchorTo(item, 'clip', new Map())).toEqual({});
    expect(wholeFilm(12.34)).toEqual({ anchor: 'time', clipId: null, start: 0, duration: 12.3 });
  });

  it('a round shape needs a square picture, and without shape it gets its own back', () => {
    const round = shapeOf(item, 'circle');
    expect(round).toMatchObject({ aspect: 1, mask: { shape: 'circle' } });
    expect(shapeOf({ ...item, ...round }, 'none')).toMatchObject({ aspect: 0 });
    expect(blurShape(item, 'none').radius).toBe(0.1);
  });

  it('removing a colour takes away the edges that would show the rectangle', () => {
    expect(removeColour(item, 'dark')).toMatchObject({ key: { mode: 'luma', invert: false, tolerance: 0.3 }, border: 0, shadow: 0, radius: 0 });
    expect(removeColour(item, 'none')).toEqual({ key: { ...item.key, mode: 'none' } });
  });

  it('a movement goes to where there is room, and one side fades', () => {
    expect(startMovement(item).motion).toMatchObject({ x: expect.closeTo(0.48) as number, easing: 'ease-in-out' });
    const faded = { ...item, ...fadeSide(item, true) };
    expect(fadeFrom(faded, 0.95).mask!.gradient).toEqual({ angle: 0, from: 0.95, to: 1 });
    expect(fadeFrom(item, 0.5)).toEqual({});
    expect(asLogo(item, 20)).toMatchObject({ role: 'logo', anchor: 'time', duration: 20, motion: null });
  });

  it('other particles bring their own amount and colours', () => {
    expect(particlesOf({ style: 'snow', density: 0.1, speed: 2, size: 1, color: '#ffffff' } as never, { id: 'rain', density: 0.5 })).toEqual({ particles: { style: 'rain', density: 0.5, speed: 2, size: 1, color: null }, source: 'particles:rain' });
  });

  it('what is pinned to something in a video moves to its scene; a blur takes its size', () => {
    const f = film([clip('a'), clip('b')]);
    const track = { clipId: 'a', boxW: 0.2, boxH: 0.3, keyframes: [] } as never;
    expect(pinnedTo(f, item, track, f.tracks.visual[0]!, true)).toMatchObject({ anchor: 'clip', clipId: 'a', start: 0, track: { offsetX: 0, offsetY: -0.2 } });
    expect(Object.keys(pinnedTo(f, item, track, f.tracks.visual[1]!, false))).toEqual(['track']);
    expect(blurOnTrack(item, { track }, f, { width: 1920, height: 1080 }).width).toBeCloseTo(0.28);
    expect(blurOnTrack({ ...item, track }, { track }, f, { width: 1920, height: 1080 })).toEqual({ track });
  });
});

it('another collage template keeps the photos, repeating them when it has more places', () => {
  const spec = { template: 'grid-2', cells: [{ source: 'a' }, { source: 'b' }], gap: 0.01 } as unknown as CollageSpec;
  const next = withTemplate(spec, 'grid-4');
  expect(next.cells!.map((c) => c.source)).toEqual(['a', 'b', 'a', 'b'].slice(0, next.cells!.length));
  const p = project(film([clip('k', { kind: 'collage', collage: spec }), clip('v')]));
  expect(patchCollage(p, 'k', next).films[0]!.tracks.visual[0]!.collage).toMatchObject({ template: 'grid-4', gap: 0.01 });
});

it('naming a chapter names the title over its first scene, and keeps it', () => {
  const captions = [{ id: 't1', text: 'Old', auto: 'chapter-caption', clipId: 'a' }, { id: 't2', text: 'Other', auto: 'chapter-caption', clipId: 'b' }] as unknown as TextItem[];
  const p = project(film([clip('a'), clip('b')], { chapters: [{ title: 'Old', time: 0 }], textItems: captions } as Partial<Film>));
  const f = nameChapter(p, 0, 'New', 'a').films[0]!;
  expect(f.chapters[0]!.title).toBe('New');
  expect(f.textItems!.map((t) => [t.text, t.locked ?? false])).toEqual([['New', true], ['Other', false]]);
  expect(nameChapter(p, 7, 'New', 'a')).toBe(p);
});

describe('texts, faces and removals', () => {
  const clip = { id: 'c1', kind: 'video', source: '/v.mp4', sourceWidth: 1920, sourceHeight: 1080, in: 2, duration: 4, video: { speed: 2 }, place: { name: 'Luarca' }, transition: { name: 'fade', duration: 0 } } as unknown as Clip;
  const film = { id: 'f1', tracks: { visual: [clip], audio: [] }, chapters: [] } as unknown as Film;
  const project = { films: [film] } as unknown as Project;

  it('a new text says the place of its scene, and is free again only when it is not automatic', () => {
    const made = newText(film, 'route-tag', { anchor: 'clip', clipId: 'c1', start: 0.5 });
    expect(made).toMatchObject({ id: 't001', text: 'Luarca', template: 'route-tag', start: 0.5 });
    const own = restyleText(addText(project, made), 't001', 'postcard');
    expect(textItems(own.films[0]!)[0]).toMatchObject({ template: 'postcard', text: 'Luarca', locked: false });
    const auto = restyleText(addText(project, { ...made, auto: 'chapter-caption' }), 't001', 'postcard');
    expect(textItems(auto.films[0]!)[0]!.locked).toBe(true);
  });

  it('another font keeps the weight, or takes the bold, or its heaviest', () => {
    expect(withFont({ weight: 400 }, { family: 'A', weights: [400, 700] }).weight).toBe(400);
    expect(withFont({ weight: 500 }, { family: 'A', weights: [400, 700] }).weight).toBe(700);
    expect(withFont({ weight: 700 }, { family: 'A', weights: [300, 400] })).toEqual({ font: 'A', weight: 400 });
  });

  it('a removal covers all the source the scene shows', () => {
    expect(newRemoval(clip, [], DEFAULT_GROW)).toMatchObject({ start: 2, end: 10, grow: null });
    expect(newRemoval(clip, [], 4).grow).toBe(4);
  });

  it('a face added by hand goes with its mark, and a blur lasts its scene', () => {
    const face = { id: 'm1', personId: 'm1', keys: [], manual: true };
    expect(withoutManual({ ...DEFAULT_FACE_BLUR, manual: [face], removed: ['m1', 't2'] }, 'm1')).toEqual({ ...DEFAULT_FACE_BLUR, removed: ['t2'] });
    expect(wholeScene(film, 'c1')).toEqual({ start: 0, duration: 4 });
  });

  it('a length is held, or given back to Muninn', () => {
    const held = holdLength(project, 'c1', 6);
    expect(held.films[0]!.tracks.visual[0]!.durationLocked).toBe(true);
    expect(holdLength(held, 'c1', null).films[0]!.tracks.visual[0]!.durationLocked).toBe(false);
  });
});
