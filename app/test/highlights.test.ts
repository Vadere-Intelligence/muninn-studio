import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { Clip, Project } from '../src/lib/types';

const calls: { method: string; params: Record<string, unknown> }[] = [];
let reply: unknown = { duration: 120, scores: [], segments: [{ start: 40, end: 46, score: 0.7, reasons: ['faces'] }], bestFrame: 41, cached: false, signals: { look: true, faces: true, sound: true, voice: true } };
let sourceSeconds = 120;

vi.mock('../src/lib/rpc', () => ({
  rpc: (method: string, params: Record<string, unknown>) => {
    calls.push({ method, params });
    return { promise: Promise.resolve(reply) };
  },
  errorMessage: (e: unknown) => String(e),
}));
vi.mock('../src/lib/hooks', () => ({ mediaInfo: () => Promise.resolve({ kind: 'video', width: 1920, height: 1080, duration: sourceSeconds }) }));
const toasts: { message: string; options?: Record<string, unknown> }[] = [];
vi.mock('sonner', () => {
  const toast = Object.assign(
    (message: string, options?: Record<string, unknown>) => {
      toasts.push({ message, options });
      return 1;
    },
    { loading: (message: string) => (toasts.push({ message }), 1), dismiss: () => undefined, error: (message: string) => (toasts.push({ message }), 1) },
  );
  return { toast };
});

import { addedVideos, autoTrimAdded, heatOf, highlightSettings, isUntouched, setHighlightSettings, trimToRanges } from '../src/lib/highlights';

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
  sourceSeconds = 120;
  reply = { duration: 120, scores: [], segments: [{ start: 40, end: 46, score: 0.7, reasons: ['faces'] }], bestFrame: 41, cached: false, signals: { look: true, faces: true, sound: true, voice: true } };
});

describe('settings', () => {
  it('are on, six seconds, one piece when the project says nothing, and are kept inside their limits', () => {
    expect(highlightSettings(projectOf([photo('a')]).films[0])).toEqual({ auto: true, seconds: 6, pieces: 1 });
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
