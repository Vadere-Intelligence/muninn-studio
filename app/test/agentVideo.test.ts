import { describe, expect, it } from 'vitest';
import { READS } from '../src/agent/rules';
import { addMark, removeMark, renameMark } from '../src/lib/chapters';
import { freezeFrame, visibleSeconds } from '../src/lib/edit';
import { DEFAULT_FACE_BLUR, setFaceBlur, togglePerson, toggleRemoved, withScope } from '../src/lib/faceBlur';
import { patchOverlay } from '../src/lib/overlay';
import { setSeparation } from '../src/lib/soundSeparation';
import { addText, itemFromTemplate, patchText } from '../src/lib/text';
import { pinnedTo, withManualKeyframe, type TrackSpec } from '../src/lib/track';
import type { Clip, FaceBlurSpec, OverlayItem } from '../src/lib/types';
import { RAMP_PRESETS, rampChange, setVideoEdit, speedChange } from '../src/lib/video';
import { newRemoval, refitToClip } from '../src/lib/videoErase';
import { clip, clipOf, project, refusal, run } from './agentFilm';

const video = (id: string, more: Partial<Clip> = {}): Clip => clip(id, { kind: 'video', source: `/v/${id}.mp4`, duration: 6, in: 2, hasAudio: true, ...more });
const lengths = [{ scene: 'v', seconds: 30 }, { scene: 'w', seconds: 9 }];
const anyId = (p: unknown): unknown => JSON.parse(JSON.stringify(p).replace(/"id":"[^"]*"/g, '"id":"new"'));

describe('video.set', () => {
  it('a speed changes the length as the slider does', () => {
    const p = project([clip('a'), video('v'), video('w')]);
    const { project: next, step } = run('video.set', p, { scenes: ['v', 'w'], speed: 0.5, lengths });
    const one = speedChange(clipOf(p, 'v'), 0.5, visibleSeconds(p.films[0]!, 1), 30);
    const half = one.change(p);
    const two = speedChange(clipOf(half, 'w'), 0.5, visibleSeconds(half.films[0]!, 2), 9);
    expect(next).toEqual(two.change(half));
    expect(step).toEqual({ kind: 'update', options: { durations: { ...one.durations, ...two.durations } } });
    expect(run('video.set', next, { scenes: ['v'], speed: 0.5, lengths }).project).toBe(next);
  });

  it('a ready ramp is the one of its button, and none takes it away', () => {
    const p = project([video('v')]);
    const { project: next } = run('video.set', p, { scenes: ['v'], ramp: 'centre', lengths });
    expect(next).toEqual(rampChange(clipOf(p, 'v'), RAMP_PRESETS[1].keys.map((k) => ({ ...k })), 6, 30).change(p));
    expect(refusal(() => run('video.set', next, { scenes: ['v'], speed: 2, lengths }))).toBe('has-ramp');
    const plain = run('video.set', next, { scenes: ['v'], ramp: 'none', speed: 2, lengths }).project;
    expect(clipOf(plain, 'v').video).toEqual({ speed: 2 });
    expect(refusal(() => run('video.set', p, { scenes: ['v'], ramp: 'end', rampKeys: [], lengths }))).toBe('one-of');
  });

  it('the rest is what the switches write, and what is already so changes nothing', () => {
    const p = project([video('v', { video: { rotate: 90 } })]);
    const { project: next } = run('video.set', p, { scenes: ['v'], reverse: true, stabilize: 'normal', denoise: 'light', turn: 'right', flipVertical: true, lengths: [] });
    expect(next).toEqual(setVideoEdit(p, 'v', { reverse: true, stabilize: 'normal', denoise: 'light', rotate: 180, flipVertical: true }));
    expect(run('video.set', p, { scenes: ['v'], reverse: false, freeze: false, slowQuality: 'auto', denoise: 'off', lengths: [] }).project).toBe(p);
    expect(refusal(() => run('video.set', project([clip('a')]), { scenes: ['a'], reverse: true, lengths: [] }))).toBe('video-only');
  });
});

describe('a ramp under a frozen picture', () => {
  const ramp = RAMP_PRESETS[1].keys.map((k) => ({ ...k }));
  const p = project([video('v', { video: { freeze: true, ramp } })]);

  it('is told, and goes when the picture moves again', () => {
    expect(READS['video.view']!(p, { scene: 'v' })).toMatchObject({ freeze: true, ramp: 'centre' });
    const app = setVideoEdit(p, 'v', { freeze: false });
    const { project: next } = run('video.set', p, { scenes: ['v'], freeze: false, ramp: 'none', lengths });
    expect(next).toEqual(rampChange(clipOf(app, 'v'), null, 6, 30).change(app));
    expect(clipOf(next, 'v').video).toBeNull();
    expect(clipOf(run('video.set', p, { scenes: ['v'], freeze: false, ramp: 'none', speed: 2, lengths }).project, 'v').video).toEqual({ speed: 2 });
    expect(clipOf(run('video.set', p, { scenes: ['v'], ramp: 'none', lengths }).project, 'v').video!.ramp ?? null).toBeNull();
  });
});

describe('moments of a video', () => {
  it('freezes a frame as the button does', () => {
    const p = project([video('v')]);
    const still = { path: '/s.png', width: 10, height: 10 };
    const expected = freezeFrame(p, 'v', 3, still, 2.5)!;
    expect(run('video.freeze_frame', p, { scene: 'v', at: 3, still, seconds: 2.5 })).toEqual({ project: expected.project, step: { kind: 'update', options: { durations: expected.durations } } });
    expect(refusal(() => run('video.freeze_frame', p, { scene: 'v', at: 7, still, seconds: 2.5 }))).toBe('outside-scene');
  });

  it('chapters are counted, named and taken away', () => {
    const p = project([video('v')]);
    const one = run('video.chapter_add', p, { scene: 'v', at: 3, title: ' La playa ' }).project;
    expect(one).toEqual(addMark(p, 'v', 3, 'La playa'));
    expect(refusal(() => run('video.chapter_add', one, { scene: 'v', at: 3.4 }))).toBe('chapter-too-near');
    expect(refusal(() => run('video.chapter_add', project([video('v', { video: { freeze: true } })]), { scene: 'v', at: 1 }))).toBe('frozen-scene');
    const two = run('video.chapter_add', one, { scene: 'v', at: 1 }).project;
    expect(run('video.chapter_change', two, { scene: 'v', chapter: 2, title: 'El mar' }).project).toEqual(renameMark(two, 'v', 5, 'El mar'));
    expect(run('video.chapter_change', two, { scene: 'v', chapter: 1, remove: true }).project).toEqual(removeMark(two, 'v', 3));
    expect(refusal(() => run('video.chapter_change', two, { scene: 'v', chapter: 3, remove: true }))).toBe('no-item');
    expect(refusal(() => run('video.chapter_change', two, { scene: 'v', chapter: 1 }))).toBe('one-of');
    expect(READS['video.view']!(two, { scene: 'v' })).toMatchObject({ chapters: [{ chapter: 1, at: 1 }, { chapter: 2, title: 'La playa', at: 3 }] });
  });
});

describe('sound and faces', () => {
  it('levels are those of a ready setting, with the ones given on top', () => {
    const p = project([video('v')]);
    expect(run('video.separate_sound', p, { scene: 'v', preset: 'no-music', noise: 0.3 }).project).toEqual(setSeparation(p, 'v', { voices: 1, music: 0, noise: 0.3 }));
    expect(clipOf(run('video.separate_sound', setSeparation(p, 'v', { voices: 1, music: 0, noise: 1 }), { scene: 'v', preset: 'original' }).project, 'v').separation).toBeUndefined();
    expect(refusal(() => run('video.separate_sound', project([video('v', { volume: 0 })]), { scene: 'v', music: 0 }))).toBe('no-own-sound');
  });

  const track = (id: string, personId: string) => ({ id, personId, keys: [{ t: 2, x: 0.5, y: 0.5, w: 0.1, h: 0.2 }], manual: false });
  const found = { ...DEFAULT_FACE_BLUR, analysis: { version: 1, from: 0, seconds: 9, persons: [{ id: 'p1', sightings: 4 }, { id: 'p2', sightings: 2 }], tracks: [track('t1', 'p1'), track('t2', 'p2')] } } as unknown as FaceBlurSpec;

  it('chooses people by number, as pressing their pictures', () => {
    const p = project([video('v')]);
    const { project: next, step } = run('video.hide_faces', p, { scene: 'v', found, scope: 'only', people: [2], style: 'pixelate' });
    expect(next).toEqual(setFaceBlur(p, 'v', { ...togglePerson(withScope(found, 'only'), 'p1'), style: 'pixelate' }));
    expect(step).toEqual({ kind: 'update' });
    expect(clipOf(next, 'v').faceBlur!.people).toEqual(['p2']);
    expect(READS['video.view']!(next, { scene: 'v' })).toMatchObject({ faces: { people: [{ person: 1, chosen: false }, { person: 2, chosen: true }], faces: [{ face: 1, hidden: false, from: 0, box: { x: 0.45, y: 0.4 } }, { face: 2, hidden: true }] } });
    expect(refusal(() => run('video.hide_faces', next, { scene: 'v', people: [3] }))).toBe('no-person');
    expect(refusal(() => run('video.hide_faces', p, { scene: 'v', found, people: [1] }))).toBe('needs-scope');
    const off = run('video.hide_faces', next, { scene: 'v', enabled: false }).project;
    expect(clipOf(off, 'v').faceBlur).toEqual({ ...clipOf(next, 'v').faceBlur, enabled: false });
    expect(run('video.hide_faces', off, { scene: 'v', enabled: false }).project).toBe(off);
  });

  it('a face shows, hides, or goes when it was put by hand', () => {
    const spec = { ...found, manual: [{ ...track('m1', 'm1'), manual: true }] };
    const p = setFaceBlur(project([video('v')]), 'v', spec);
    expect(run('video.face_change', p, { scene: 'v', items: [1], change: 'show' }).project).toEqual(setFaceBlur(p, 'v', toggleRemoved(spec, 't1')));
    expect(run('video.face_change', p, { scene: 'v', items: [1], change: 'hide' }).project).toBe(p);
    expect(clipOf(run('video.face_change', p, { scene: 'v', items: [3], change: 'remove' }).project, 'v').faceBlur!.manual).toEqual([]);
    expect(refusal(() => run('video.face_change', p, { scene: 'v', items: [1], change: 'remove' }))).toBe('not-by-hand');
  });
});

describe('removals and following', () => {
  const keys = [{ t: 3, maskWidth: 2, maskHeight: 2, mask: '0,4' }];

  it('a removal covers the scene, and its list changes by number', () => {
    const p = project([video('v')]);
    const next = READS['video.next_erases']!(p, { scene: 'v', keys, grow: 18 }) as { removals: unknown[]; active: number };
    expect(anyId(next)).toEqual(anyId({ removals: [newRemoval(clipOf(p, 'v'), keys, 18)], active: 1 }));
    const put = run('video.erase', p, { scene: 'v', removals: next.removals }).project;
    expect(READS['video.next_erases']!(put, { scene: 'v', items: [1], change: 'off' })).toMatchObject({ removals: [{ enabled: false }], active: 0 });
    expect(READS['video.next_erases']!(put, { scene: 'v', items: [1], change: 'remove' })).toEqual({ removals: [], active: 0 });
    const longer = setVideoEdit(put, 'v', { speed: 2 });
    expect(READS['video.next_erases']!(longer, { scene: 'v', change: 'fill-again' })).toEqual({ removals: refitToClip(clipOf(longer, 'v').video!.erase!, clipOf(longer, 'v')), active: 1 });
    expect(clipOf(run('video.erase', put, { scene: 'v', removals: [] }).project, 'v').video?.erase ?? null).toBeNull();
  });

  const path: TrackSpec = { clipId: 'v', sourceIn: 2, keyframes: [{ t: 0, x: 0.2, y: 0.2 }, { t: 5, x: 0.6, y: 0.2 }], boxW: 0.1, boxH: 0.1, smoothing: 0.3, offsetX: 0, offsetY: 0 } as TrackSpec;

  it('a text goes above the object, a layer on it, and the path is put right by hand', () => {
    const text = itemFromTemplate('postcard', 't001', { anchor: 'time', clipId: null, start: 0 }, 'Hola');
    const layer = { id: 'o1', kind: 'sticker', source: 'sticker:star', role: 'sticker', anchor: 'time', start: 0, duration: 2, x: 0.5, y: 0.5 } as unknown as OverlayItem;
    const p = addText(project([clip('a'), video('v')], { overlays: [layer] }), text);
    const film = p.films[0]!;
    const withText = run('video.follow', p, { text: 't001', scene: 'v', track: path }).project;
    expect(withText).toEqual(patchText(p, 't001', pinnedTo(film, text, path, clipOf(p, 'v'), true)));
    const withLayer = run('video.follow', p, { layer: 'o1', scene: 'v', track: path }).project;
    expect(withLayer).toEqual(patchOverlay(p, 'o1', pinnedTo(film, layer, path, clipOf(p, 'v'), false)));
    const track = withLayer.films[0]!.overlays![0]!.track!;
    const fixed = run('video.follow_change', withLayer, { layer: 'o1', at: 3, point: { x: 0.9, y: 0.1 }, smoothing: 0.5 }).project;
    expect(fixed.films[0]!.overlays![0]!.track).toEqual({ ...withManualKeyframe(track, 3, 0.9, 0.1), smoothing: 0.5 });
    expect(run('video.follow_change', fixed, { layer: 'o1', detach: true }).project.films[0]!.overlays![0]!.track).toBeNull();
    expect(refusal(() => run('video.follow_change', p, { layer: 'o1', detach: true }))).toBe('follows-nothing');
    expect(refusal(() => run('video.follow_change', withLayer, { layer: 'o1', at: 1 }))).toBe('needs-point');
    expect(refusal(() => run('video.follow', p, { layer: 'o2', scene: 'v', track: path }))).toBe('no-layer');
    expect(refusal(() => run('video.follow', p, { scene: 'v', track: path }))).toBe('one-of');
  });
});
