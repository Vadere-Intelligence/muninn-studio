import { describe, expect, it } from 'vitest';
import type { Clip, Project, VideoEraseOp } from '../src/lib/types';
import { isDefaultEdit, setVideoEdit } from '../src/lib/video';
import { activeErases, clipWindow, coversClip, erasesOf, etaText, keyNear, needsRun, refitToClip, removalLabel, trackWarning, withKey } from '../src/lib/videoErase';

const key = (t: number, mask = '0,10,0') => ({ t, maskWidth: 10, maskHeight: 1, mask });
const op = (over: Partial<VideoEraseOp> = {}): VideoEraseOp => ({ id: 'a', start: 2, end: 8, keys: [key(3)], ...over });
const clip = (over: Partial<Clip> = {}): Clip => ({ id: 'c1', kind: 'video', source: '/v.mp4', sourceWidth: 1920, sourceHeight: 1080, in: 3, duration: 4, fit: 'cover', ...over }) as Clip;

describe('video removal helpers', () => {
  it('the window of a clip follows its speed', () => {
    expect(clipWindow(clip())).toEqual({ start: 3, end: 7 });
    expect(clipWindow(clip({ video: { speed: 2 } }))).toEqual({ start: 3, end: 11 });
  });

  it('only switched-on removals with a mask count', () => {
    expect(activeErases([op(), op({ id: 'b', enabled: false }), op({ id: 'c', keys: [] })]).map((o) => o.id)).toEqual(['a']);
  });

  it('a removal covers the clip only while the clip stays inside it', () => {
    expect(coversClip([op()], clip())).toBe(true);
    expect(coversClip([op()], clip({ in: 1 }))).toBe(false);
    expect(coversClip([op()], clip({ duration: 9 }))).toBe(false);
    expect(coversClip([op({ enabled: false })], clip({ in: 1 }))).toBe(true);
  });

  it('the removals are refitted to the whole clip window and a missing result is reported', () => {
    expect(refitToClip([op()], clip({ in: 1, duration: 9 }))).toMatchObject([{ start: 1, end: 10 }]);
    expect(needsRun('ready', [op()], clip())).toBeNull();
    expect(needsRun('missing', [op()], clip())).toBe('missing');
    expect(needsRun('outOfDate', [op()], clip())).toBe('missing');
    expect(needsRun('ready', [op()], clip({ duration: 9 }))).toBe('stale');
    expect(needsRun('missing', [op({ enabled: false })], clip())).toBeNull();
  });

  it('marked frames stay sorted and the same moment is replaced', () => {
    const keys = withKey(withKey([], key(5)), key(2));
    expect(keys.map((k) => k.t)).toEqual([2, 5]);
    expect(withKey(keys, key(5.01, '0,5,5')).find((k) => Math.abs(k.t - 5) < 0.1)?.mask).toBe('0,5,5');
    expect(withKey(keys, key(5.01)).length).toBe(2);
    expect(keyNear(keys, 2.02)?.t).toBe(2);
    expect(keyNear(keys, 3)).toBeNull();
  });

  it('the time left reads naturally', () => {
    expect(etaText(null)).toBe('');
    expect(etaText(2)).toBe('unos segundos');
    expect(etaText(42)).toBe('42 s');
    expect(etaText(125)).toBe('2 min 5 s');
  });

  it('warns when the object is large for most of the clip', () => {
    expect(trackWarning(0.2)).toBeNull();
    expect(trackWarning(0.5)).toBe('No hay fondo que recuperar; puede no quedar natural.');
  });

  it('labels removals by their range', () => {
    expect(removalLabel(op({ start: 3, end: 67 }), 1)).toBe('Objeto 2 · 0:03 a 1:07');
  });

  it('a clip with removals is an edited clip and goes back to plain when they are all removed', () => {
    expect(isDefaultEdit({ erase: [op()] })).toBe(false);
    expect(isDefaultEdit({ erase: [] })).toBe(true);
    const project = { films: [{ tracks: { visual: [clip()] }, excluded: [] }] } as unknown as Project;
    const edit = (p: Project): Clip => p.films[0]!.tracks.visual[0]!;
    const withErase = setVideoEdit(project, 'c1', { erase: [op()] });
    expect(erasesOf(edit(withErase)).length).toBe(1);
    const without = setVideoEdit(withErase, 'c1', { erase: null });
    expect(edit(without).video ?? null).toBeNull();
  });
});
