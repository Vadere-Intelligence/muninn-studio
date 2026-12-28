import { describe, expect, it } from 'vitest';
import { CANVASES, canvasOf } from '../src/lib/canvas';
import { DEFAULT_CUSTOM, settingsFor } from '../src/lib/exportProfiles';
import { availableParts, copySettings, pasteSettings } from '../src/lib/pasteSettings';
import type { Clip, Project } from '../src/lib/types';

const photo = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 4000, sourceHeight: 3000, duration: 4, fit: 'cover', transition: { name: 'fade', duration: 1 }, ...extra });
const video = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'video', source: `/v/${id}.mp4`, sourceWidth: 1920, sourceHeight: 1080, duration: 8, fit: 'cover', in: 0, transition: { name: 'fade', duration: 1 }, ...extra });

const kb = { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.2, y: 0.1, w: 0.6, h: 0.6 }, easing: 'ease-in-out' as const };

function project(clips: Clip[]): Project {
  return {
    version: 1,
    name: 'x',
    seed: 1,
    style: 'soft',
    output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
    films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
  } as unknown as Project;
}

const clipOf = (p: Project, id: string): Clip => p.films[0]!.tracks.visual.find((c) => c.id === id)!;

describe('paste settings on many scenes', () => {
  const source = photo('s', {
    look: { preset: 'cine', exposure: 0.4, vignette: 0.3, grain: 0.2, crop: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, rotate: 90, restore: 'faces', redEye: [{ x: 0.5, y: 0.5, r: 0.02 }] },
    kenBurns: kb,
    transition: { name: 'wipe-left', duration: 2 },
  });

  it('copies a snapshot that later edits of the scene do not change', () => {
    const snap = copySettings(source);
    expect(snap.look).toMatchObject({ preset: 'cine', exposure: 0.4 });
    expect(snap.frameLook).toEqual({ crop: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, rotate: 90 });
    expect(snap.effectsLook).toEqual({ vignette: 0.3, grain: 0.2, restore: 'faces' });
    // red eyes are about one picture: they never travel
    expect(JSON.stringify(snap)).not.toContain('redEye');
    source.kenBurns!.to.x = 0.9;
    expect(snap.kenBurns!.to.x).toBe(0.2);
    source.kenBurns!.to.x = 0.2;
  });

  it('pastes only the parts that were ticked', () => {
    const snap = copySettings(source);
    const p = project([source, photo('a', { look: { preset: 'frio', warmth: -0.2, vignette: 0.9 } }), photo('b'), photo('last')]);
    const result = pasteSettings(p, ['a', 'b'], snap, ['look']);
    expect(result.changed).toBe(2);
    const a = clipOf(result.project, 'a');
    // the look part is replaced, the effects (vignette) and the rest of the clip are left alone
    expect(a.look).toMatchObject({ preset: 'cine', exposure: 0.4, vignette: 0.9 });
    expect(a.look?.warmth).toBeUndefined();
    expect(a.kenBurns ?? null).toBeNull();
    expect(a.transition).toEqual({ name: 'fade', duration: 1 });
  });

  it('pastes the framing: camera move, fit, crop and turn', () => {
    const snap = copySettings(source);
    const r = pasteSettings(project([source, photo('a', { look: { preset: 'frio' } })]), ['a'], snap, ['frame']);
    const a = clipOf(r.project, 'a');
    expect(a.kenBurns).toEqual(kb);
    expect(a.look).toMatchObject({ preset: 'frio', rotate: 90 });
    expect(a.locked).toBe(true);
  });

  it('pastes the effects and the transition', () => {
    const snap = copySettings(source);
    const r = pasteSettings(project([source, photo('a'), photo('z')]), ['a', 'z'], snap, ['effects', 'transition']);
    expect(clipOf(r.project, 'a').look).toEqual({ vignette: 0.3, grain: 0.2, restore: 'faces', restoreAmount: undefined });
    expect(clipOf(r.project, 'a').transition).toEqual({ name: 'wipe-left', duration: 2, locked: true });
    // the last scene of the film has no outgoing transition
    expect(clipOf(r.project, 'z').transition).toEqual({ name: 'fade', duration: 1 });
  });

  it('does nothing to the scene it came from and says when nothing changed', () => {
    const snap = copySettings(source);
    const r = pasteSettings(project([source, photo('a')]), ['s'], snap, ['look', 'frame', 'effects', 'transition']);
    expect(r.changed).toBe(0);
    const again = pasteSettings(r.project, ['a'], snap, ['look']);
    expect(pasteSettings(again.project, ['a'], snap, ['look']).changed).toBe(0);
  });

  it('does not push a photo look on a video and keeps the kinds apart', () => {
    const v = video('v', { kenBurns: kb, video: { stabilize: 'strong', speed: 2 } });
    const snapV = copySettings(v);
    expect(availableParts(snapV)).toEqual(['frame', 'effects', 'transition']);
    const r = pasteSettings(project([v, photo('a'), video('w')]), ['a', 'w'], snapV, ['look', 'frame', 'effects']);
    // a photo gets no framing from a video; the other video gets the move and the steadying
    expect(clipOf(r.project, 'a').kenBurns ?? null).toBeNull();
    expect(clipOf(r.project, 'w').kenBurns).toEqual(kb);
    expect(clipOf(r.project, 'w').video).toEqual({ stabilize: 'strong' });
  });

  it('carries the stabilising where the panel of the video writes it, and only that', () => {
    const p = project([video('a', { video: { stabilize: 'soft' } }), video('b', { video: { speed: 2, stabilize: 'strong' } }), video('c'), video('old', { stabilize: true })]);
    const paste = (from: string, to: string): Clip => clipOf(pasteSettings(p, [to], copySettings(clipOf(p, from)), ['effects']).project, to);
    expect(paste('a', 'b').video).toEqual({ speed: 2, stabilize: 'soft' });
    // one without it takes it away, as before
    expect(paste('c', 'b').video).toEqual({ speed: 2, stabilize: 'off' });
    expect(paste('c', 'old').stabilize).toBeUndefined();
    // a film of an older version has it in a field of its own
    expect(paste('old', 'c').video).toEqual({ stabilize: 'normal' });
    expect(pasteSettings(p, ['c'], copySettings(clipOf(p, 'c')), ['effects']).changed).toBe(0);
    expect(pasteSettings(project([video('a'), video('c')]), ['c'], copySettings(video('a')), ['effects']).changed).toBe(0);
  });

  it('offers only what the scene has', () => {
    expect(availableParts(copySettings(photo('p', { transition: null })))).toEqual(['look', 'frame', 'effects']);
    expect(availableParts(copySettings(source))).toEqual(['look', 'frame', 'effects', 'transition']);
  });
});

describe('canvas shapes', () => {
  it('names the shape of the output', () => {
    expect(canvasOf({ width: 1920, height: 1080 })).toBe('16:9');
    expect(canvasOf({ width: 1080, height: 1920 })).toBe('9:16');
    expect(canvasOf({ width: 1080, height: 1080 })).toBe('1:1');
    expect(canvasOf({ width: 1080, height: 1350 })).toBe('4:5');
    expect(canvasOf({ width: 1440, height: 1080 })).toBe('4:3');
    expect(canvasOf({ width: 2520, height: 1080 })).toBe('21:9');
    expect(canvasOf({ width: 1000, height: 1400 })).toBe('custom');
    expect(CANVASES.map((c) => c.id)).toEqual(['16:9', '9:16', '1:1', '4:5', '4:3', '21:9']);
  });
});

describe('8K and HDR10 in the export settings', () => {
  it('asks for HDR10 only with HEVC in a container that carries it', () => {
    expect(settingsFor('custom', { ...DEFAULT_CUSTOM, size: '4320p', codec: 'hevc', hdr: true }).hdr).toBe(true);
    expect(settingsFor('custom', { ...DEFAULT_CUSTOM, size: '4320p', codec: 'hevc', hdr: true }).resolution).toBe('4320p');
    expect(settingsFor('custom', { ...DEFAULT_CUSTOM, codec: 'h264', hdr: true }).hdr).toBe(false);
    expect(settingsFor('custom', { ...DEFAULT_CUSTOM, codec: 'hevc', format: 'webm', hdr: true }).hdr).toBe(false);
    expect(settingsFor('hq', DEFAULT_CUSTOM).hdr).toBeUndefined();
  });
});
