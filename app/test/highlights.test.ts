import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { Clip, Project } from '../src/lib/types';

const calls: { method: string; params: Record<string, unknown> }[] = [];
let reply: unknown = { duration: 120, scores: [], segments: [{ start: 40, end: 46, score: 0.7, reasons: ['faces'] }], bestFrame: 41, cached: false, signals: { look: true, faces: true, sound: true, voice: true } };
let sourceSeconds = 120;

let handler: ((params: Record<string, unknown>) => Promise<unknown>) | null = null;
let cancels = 0;
vi.mock('../src/lib/rpc', () => ({
  rpc: (method: string, params: Record<string, unknown>) => {
    calls.push({ method, params });
    return { promise: handler ? handler(params) : Promise.resolve(reply), cancel: () => void cancels++ };
  },
  errorMessage: (e: unknown) => (e instanceof Error ? e.message : String(e)),
  isCancelled: (e: unknown) => e instanceof Error && e.message === 'cancelled',
}));
vi.mock('../src/lib/hooks', () => ({ mediaInfo: () => Promise.resolve({ kind: 'video', width: 1920, height: 1080, duration: sourceSeconds }) }));
const toasts: { message: string; options?: Record<string, unknown> }[] = [];
let dismissed = 0;
vi.mock('sonner', () => {
  const toast = Object.assign(
    (message: string, options?: Record<string, unknown>) => {
      toasts.push({ message, options });
      return 1;
    },
    { loading: (message: string, options?: Record<string, unknown>) => (toasts.push({ message, options }), 1), dismiss: () => void dismissed++, error: (message: string, options?: Record<string, unknown>) => (toasts.push({ message, options }), 1) },
  );
  return { toast };
});

import { addedVideos, autoTrimAdded, canTrimToRanges, findHighlights, heatOf, isApplied, highlightSettings, isUntouched, setHighlightSettings, trimToRanges } from '../src/lib/highlights';

const video = (id: string, over: Partial<Clip> = {}): Clip => ({ id, kind: 'video', source: `/v/${id}.mp4`, sourceWidth: 1920, sourceHeight: 1080, duration: 8, fit: 'cover', transition: { name: 'fade', duration: 1 }, ...over });
const photo = (id: string): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 100, sourceHeight: 100, duration: 4, fit: 'cover', transition: { name: 'fade', duration: 1 } });
const projectOf = (clips: Clip[], highlights?: Project['films'][0]['highlights']): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [], ...(highlights ? { highlights } : {}) }],
});

/** A session that applies edits straight away, remembering the steps the server would be asked for. */
function fakeSession(start: Project) {
  let present = start;
  const steps: unknown[] = [];
  return {
    steps,
    get present() {
      return present;
    },
    current: () => present,
    edit: (change: (p: Project) => Project, step?: unknown) => {
      present = change(present);
      steps.push(step);
    },
    undoAction: () => () => undefined,
  };
}

beforeEach(() => {
  calls.length = 0;
  toasts.length = 0;
  handler = null;
  cancels = 0;
  dismissed = 0;
  sourceSeconds = 120;
  reply = { duration: 120, scores: [], segments: [{ start: 40, end: 46, score: 0.7, reasons: ['faces'] }], bestFrame: 41, cached: false, signals: { look: true, faces: true, sound: true, voice: true } };
});

describe('settings', () => {
  it('are on, six seconds, one piece when the project says nothing, and are kept inside their limits', () => {
    expect(highlightSettings(projectOf([photo('a')]).films[0])).toEqual({ auto: true, seconds: 6, pieces: 1 });
    // a film made by hand trims nothing by itself unless the person turned it on (R1-15)
    const manual = { ...projectOf([photo('a')]).films[0]!, manual: true };
    expect(highlightSettings(manual).auto).toBe(false);
    expect(highlightSettings({ ...manual, highlights: { auto: true } }).auto).toBe(true);
    expect(highlightSettings(projectOf([photo('a')], { auto: false, seconds: 99, pieces: 9 }).films[0])).toEqual({ auto: false, seconds: 20, pieces: 3 });
    const next = setHighlightSettings(projectOf([photo('a')]), { seconds: 10 });
    expect(next.films[0]!.highlights).toEqual({ auto: true, seconds: 10, pieces: 1 });
  });
});

describe('heat strip', () => {
  it('stretches the scores over what the video has and never exceeds the number of columns', () => {
    const heat = heatOf([0.2, 0.2, 0.6, 0.2]);
    expect(Math.max(...heat)).toBe(1);
    expect(Math.min(...heat)).toBe(0);
    expect(heatOf(Array.from({ length: 1000 }, (_, i) => i / 1000), 160)).toHaveLength(160);
    expect(heatOf([0.3, 0.3, 0.3]).every((v) => v === 0)).toBe(true);
    expect(heatOf([])).toEqual([]);
  });
});

describe('trimToRanges', () => {
  it('trims a scene with the same fields a hand trim writes, and fixes its length', () => {
    const p = projectOf([photo('a'), video('b', { duration: 8 }), photo('c')]);
    const done = trimToRanges(p, 'b', [{ start: 40, end: 46 }])!;
    const b = done.project.films[0]!.tracks.visual[1]!;
    expect(b.in).toBe(40);
    expect(b.duration).toBe(6);
    expect(b.durationLocked).toBe(true);
    expect(b.transition).toEqual({ name: 'fade', duration: 1 });
    expect(done.durations).toEqual({ b: 6 });
    expect(done.ids).toEqual(['b']);
  });

  it('makes several pieces separate scenes of one source, in order, joined by cuts', () => {
    const p = projectOf([photo('a'), video('b'), photo('c')]);
    const done = trimToRanges(p, 'b', [{ start: 10, end: 13 }, { start: 50, end: 53.5 }, { start: 90, end: 93 }])!;
    const visual = done.project.films[0]!.tracks.visual;
    expect(visual.map((c) => c.id)).toEqual(['a', 'b', 'c001', 'c002', 'c']);
    expect(visual.slice(1, 4).map((c) => c.in)).toEqual([10, 50, 90]);
    expect(visual.slice(1, 4).every((c) => c.source === '/v/b.mp4' && c.durationLocked)).toBe(true);
    expect(visual[1]!.transition!.duration).toBe(0);
    expect(visual[2]!.transition!.duration).toBe(0);
    expect(visual[3]!.transition).toEqual({ name: 'fade', duration: 1 });
    expect(done.durations).toEqual({ b: 3, c001: 3.5, c002: 3 });
  });

  it('counts a faster or slower scene by the source it plays', () => {
    const p = projectOf([video('b', { video: { speed: 2 } as Clip['video'] })]);
    const done = trimToRanges(p, 'b', [{ start: 10, end: 20 }])!;
    expect(done.project.films[0]!.tracks.visual[0]!.duration).toBe(5);
    expect(done.durations).toEqual({ b: 5 });
  });

  it('does nothing for a photo or an empty list', () => {
    const p = projectOf([photo('a'), video('b')]);
    expect(trimToRanges(p, 'a', [{ start: 0, end: 3 }])).toBeNull();
    expect(trimToRanges(p, 'b', [])).toBeNull();
    expect(trimToRanges(p, 'zzz', [{ start: 0, end: 3 }])).toBeNull();
  });
});

describe('which videos are trimmed on their own', () => {
  it('only a video that nobody has trimmed', () => {
    expect(isUntouched(video('a'))).toBe(true);
    expect(isUntouched(video('a', { in: 12 }))).toBe(false);
    expect(isUntouched(video('a', { durationLocked: true }))).toBe(false);
    expect(isUntouched(photo('a'))).toBe(false);
  });

  it('finds the videos an add brought in', () => {
    const before = projectOf([photo('a'), video('b')]);
    const after = projectOf([photo('a'), video('b'), video('c'), photo('d')]);
    expect(addedVideos(before, after).map((c) => c.id)).toEqual(['c']);
  });
});

describe('autoTrimAdded', () => {
  it('trims a new long video once, in a single edit, and says so with an undo', async () => {
    const before = projectOf([photo('a')]);
    const after = projectOf([photo('a'), video('b')]);
    const s = fakeSession(after);
    await autoTrimAdded(s as never, before, after);
    expect(calls).toEqual([{ method: 'video.highlights', params: { path: '/v/b.mp4', seconds: 6, pieces: 1 } }]);
    const b = s.present.films[0]!.tracks.visual[1]!;
    expect([b.in, b.duration, b.durationLocked]).toEqual([40, 6, true]);
    expect(s.steps).toEqual([{ kind: 'update', options: { durations: { b: 6 } } }]);
    const last = toasts[toasts.length - 1]!;
    expect((last.options as { action: { label: string } }).action.label).toBeTruthy();
  });

  it('leaves short videos, switched-off projects and hand-trimmed videos alone', async () => {
    const before = projectOf([photo('a')]);
    sourceSeconds = 20;
    let s = fakeSession(projectOf([photo('a'), video('b')]));
    await autoTrimAdded(s as never, before, s.present);
    expect(s.steps).toHaveLength(0);

    sourceSeconds = 120;
    s = fakeSession(projectOf([photo('a'), video('b')], { auto: false }));
    await autoTrimAdded(s as never, before, s.present);
    expect(s.steps).toHaveLength(0);

    s = fakeSession(projectOf([photo('a'), video('b', { in: 12, durationLocked: true })]));
    await autoTrimAdded(s as never, before, s.present);
    expect(s.steps).toHaveLength(0);
    expect(calls).toHaveLength(0);
  });

  it('skips a video the person trimmed while the search ran', async () => {
    const before = projectOf([photo('a')]);
    const after = projectOf([photo('a'), video('b')]);
    const s = fakeSession(after);
    reply = {
      duration: 120,
      scores: [],
      segments: [{ start: 40, end: 46, score: 0.7, reasons: [] }],
      bestFrame: 0,
      cached: false,
      signals: { look: true, faces: true, sound: true, voice: true },
    };
    const original = s.edit;
    // the person trims by hand just before the automatic edit lands
    s.edit = (change, step) => original((p) => change({ ...p, films: [{ ...p.films[0]!, tracks: { ...p.films[0]!.tracks, visual: p.films[0]!.tracks.visual.map((c) => (c.id === 'b' ? { ...c, in: 5, durationLocked: true } : c)) } }] }), step);
    await autoTrimAdded(s as never, before, after);
    const b = s.present.films[0]!.tracks.visual[1]!;
    expect(b.in).toBe(5);
  });

  it('uses the length and pieces of the project', async () => {
    const before = projectOf([photo('a')]);
    const s = fakeSession(projectOf([photo('a'), video('b')], { auto: true, seconds: 10, pieces: 2 }));
    await autoTrimAdded(s as never, before, s.present);
    expect(calls[0]!.params).toEqual({ path: '/v/b.mp4', seconds: 10, pieces: 2 });
  });
});

describe('autoTrimAdded: leaving, failing, sharing a toast', () => {
  it('does nothing when the editor was closed before the search began', async () => {
    const before = projectOf([photo('a')]);
    const s = fakeSession(projectOf([photo('a'), video('b')]));
    const controller = new AbortController();
    controller.abort();
    await autoTrimAdded(s as never, before, s.present, { signal: controller.signal });
    expect(calls).toHaveLength(0);
    expect(s.steps).toHaveLength(0);
  });

  it('cancels the call, edits nothing and dismisses the notice when the editor closes while searching', async () => {
    const before = projectOf([photo('a')]);
    const s = fakeSession(projectOf([photo('a'), video('b')]));
    const controller = new AbortController();
    handler = () => new Promise(() => undefined);
    const done = autoTrimAdded(s as never, before, s.present, { signal: controller.signal, toastId: 'add' });
    await new Promise((r) => setTimeout(r, 0));
    expect(calls).toHaveLength(1);
    // the «added» notice is closed rather than updated in place (it may already be closing on its own timer)
    expect(dismissed).toBe(1);
    expect(toasts[0]!.options).toBeUndefined();
    handler = null;
    controller.abort();
    await done;
    expect(cancels).toBe(1);
    expect(dismissed).toBe(2);
    expect(s.steps).toHaveLength(0);
  });

  it('rejects findHighlights as cancelled when the signal fires after the reply', async () => {
    const controller = new AbortController();
    handler = async () => {
      controller.abort();
      return reply;
    };
    await expect(findHighlights('/v/b.mp4', 6, 1, controller.signal)).rejects.toThrow('cancelled');
    expect(cancels).toBe(1);
  });

  it('trims the videos that worked when one fails, and names the one that did not', async () => {
    const before = projectOf([photo('a')]);
    const s = fakeSession(projectOf([photo('a'), video('b'), video('c'), video('d')]));
    handler = (params) => (params.path === '/v/c.mp4' ? Promise.reject(new Error('damaged file')) : Promise.resolve(reply));
    await autoTrimAdded(s as never, before, s.present);
    const visual = s.present.films[0]!.tracks.visual;
    expect(visual.find((c) => c.id === 'b')!.in).toBe(40);
    expect(visual.find((c) => c.id === 'c')!.in).toBeUndefined();
    expect(visual.find((c) => c.id === 'd')!.in).toBe(40);
    const last = toasts[toasts.length - 1]!;
    expect(last.message).toBeTruthy();
    expect(String((last.options as { description: string }).description)).toContain('c.mp4');
  });

  it('shows the error when every video fails, and edits nothing', async () => {
    const before = projectOf([photo('a')]);
    const s = fakeSession(projectOf([photo('a'), video('b')]));
    handler = () => Promise.reject(new Error('damaged file'));
    await autoTrimAdded(s as never, before, s.present);
    expect(s.steps).toHaveLength(0);
    expect(String((toasts[toasts.length - 1]!.options as { description: string }).description)).toBe('damaged file');
  });

  it('counts only the videos that were really trimmed in the final notice', async () => {
    const before = projectOf([photo('a')]);
    const s = fakeSession(projectOf([photo('a'), video('b'), video('c')]));
    handler = async (params) => {
      if (params.path === '/v/c.mp4') {
        // the person trims c by hand while b is being searched
        s.edit((p) => ({ ...p, films: [{ ...p.films[0]!, tracks: { ...p.films[0]!.tracks, visual: p.films[0]!.tracks.visual.map((c) => (c.id === 'c' ? { ...c, in: 3, durationLocked: true } : c)) } }] }));
      }
      return reply;
    };
    await autoTrimAdded(s as never, before, s.present);
    const last = toasts[toasts.length - 1]!;
    expect(last.message).toContain('b.mp4');
  });
});

describe('trimToRanges and clips it cannot cut', () => {
  it('refuses a reversed scene and one with a speed ramp', () => {
    const reversed = video('r', { video: { reverse: true } as Clip['video'] });
    const ramped = video('s', { video: { ramp: [{ t: 0, speed: 1 }, { t: 1, speed: 2 }] } as unknown as Clip['video'] });
    const p = projectOf([reversed, ramped, video('ok')]);
    expect(canTrimToRanges(reversed)).toBe(false);
    expect(canTrimToRanges(ramped)).toBe(false);
    expect(canTrimToRanges(video('ok'))).toBe(true);
    expect(trimToRanges(p, 'r', [{ start: 0, end: 3 }, { start: 10, end: 13 }])).toBeNull();
    expect(trimToRanges(p, 's', [{ start: 0, end: 3 }])).toBeNull();
  });
});

describe('«applied» follows the clip', () => {
  it('is true only while the clip holds the suggested trim (a global undo makes it false)', () => {
    const ranges = [{ start: 40, end: 46 }];
    expect(isApplied(video('a', { in: 40, durationLocked: true }), ranges)).toBe(true);
    expect(isApplied(video('a'), ranges)).toBe(false);
    expect(isApplied(video('a', { in: 12, durationLocked: true }), ranges)).toBe(false);
    expect(isApplied(video('a', { in: 40, durationLocked: true }), [])).toBe(false);
  });
});
