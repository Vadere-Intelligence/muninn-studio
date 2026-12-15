import { describe, expect, it } from 'vitest';
import { setClipLooks } from '../src/lib/look';
import {
  beforeAfter,
  diffLooks,
  historyOf,
  jumpTo,
  lookAt,
  MAX_STEPS,
  MERGE_MS,
  recordLook,
  recordRetouches,
  redoStep,
  removeStep,
  setRetouches,
  stepLabel,
  undoStep,
  type RetouchHistory,
} from '../src/lib/retouchHistory';
import type { Clip, Project } from '../src/lib/types';

const photo = (id: string, extra: Partial<Clip> = {}): Clip => ({ id, kind: 'photo', source: `${id}.jpg`, sourceWidth: 10, sourceHeight: 10, duration: 3, fit: 'cover', ...extra });

const project = (visual: Clip[]): Project => ({
  version: 1,
  name: 'p',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'f', tracks: { visual, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});

const clipOf = (p: Project, id: string): Clip => p.films[0]!.tracks.visual.find((c) => c.id === id)!;
const empty: RetouchHistory = { steps: [], position: 0 };
const T0 = Date.parse('2026-12-14T10:00:00Z');

describe('retouch stack', () => {
  it('records each change of the look as a step with its kind, label, params and time', () => {
    let h = recordLook(empty, { preset: 'warm' }, T0);
    h = recordLook(h, { preset: 'warm', exposure: 0.3 }, T0 + 10_000);
    expect(h.position).toBe(2);
    expect(h.steps.map((s) => s.kind)).toEqual(['filter', 'adjust']);
    expect(h.steps[1]!.params).toEqual({ exposure: 0.3 });
    expect(h.steps[1]!.at).toBe(new Date(T0 + 10_000).toISOString());
    expect(h.steps[0]!.label.length).toBeGreaterThan(0);
    expect(lookAt(h)).toEqual({ preset: 'warm', exposure: 0.3 });
  });

  it('records nothing when the look did not change', () => {
    const h = recordLook(empty, { contrast: 0.2 }, T0);
    expect(recordLook(h, { contrast: 0.2 }, T0 + 5000)).toBe(h);
  });

  it('joins a quick second change of the same settings into one step (a slider moved twice)', () => {
    let h = recordLook(empty, { exposure: 0.1 }, T0);
    h = recordLook(h, { exposure: 0.2 }, T0 + MERGE_MS / 2);
    expect(h.steps).toHaveLength(1);
    expect(h.steps[0]!.params).toEqual({ exposure: 0.2 });
    // later, it is a step of its own
    h = recordLook(h, { exposure: 0.4 }, T0 + 10 * MERGE_MS);
    expect(h.steps).toHaveLength(2);
  });

  it('undoes and redoes, and a new retouch drops what could be redone', () => {
    let h = recordLook(empty, { preset: 'warm' }, T0);
    h = recordLook(h, { preset: 'warm', exposure: 0.3 }, T0 + 10_000);
    const undone = undoStep(h);
    expect(undone.history.position).toBe(1);
    expect(undone.look).toEqual({ preset: 'warm' });
    const redone = redoStep(undone.history);
    expect(redone.look).toEqual({ preset: 'warm', exposure: 0.3 });
    const branched = recordLook(undone.history, { preset: 'warm', contrast: 0.5 }, T0 + 20_000);
    expect(branched.steps.map((s) => s.params)).toEqual([{ preset: 'warm' }, { contrast: 0.5 }]);
    expect(undoStep({ steps: [], position: 0 }).history.position).toBe(0);
  });

  it('jumps to any point: 0 is the photo as it came', () => {
    let h = recordLook(empty, { preset: 'warm' }, T0);
    h = recordLook(h, { preset: 'warm', exposure: 0.3 }, T0 + 10_000);
    expect(jumpTo(h, 0).look).toBeNull();
    expect(jumpTo(h, 1).look).toEqual({ preset: 'warm' });
    expect(jumpTo(h, 99).history.position).toBe(2);
  });

  it('takes out a step in the middle and keeps the later ones', () => {
    let h = recordLook(empty, { preset: 'warm' }, T0);
    h = recordLook(h, { preset: 'warm', exposure: 0.3 }, T0 + 10_000);
    h = recordLook(h, { preset: 'warm', exposure: 0.3, contrast: 0.2 }, T0 + 20_000);
    const middle = h.steps[1]!.id;
    const out = removeStep(h, middle);
    expect(out.history.steps).toHaveLength(2);
    expect(out.history.position).toBe(2);
    expect(out.look).toEqual({ preset: 'warm', contrast: 0.2 });
    // an unknown id changes nothing
    expect(removeStep(h, 'nope').history).toBe(h);
  });

  it('removing a step that later steps changed again keeps the later value', () => {
    let h = recordLook(empty, { exposure: 0.1 }, T0);
    h = recordLook(h, { exposure: 0.5 }, T0 + 10_000);
    expect(removeStep(h, h.steps[0]!.id).look).toEqual({ exposure: 0.5 });
  });

  it('gives the look before and after a step for its before / after', () => {
    let h = recordLook(empty, { preset: 'warm' }, T0);
    h = recordLook(h, { preset: 'warm', exposure: 0.3 }, T0 + 10_000);
    expect(beforeAfter(h, h.steps[1]!.id)).toEqual({ before: { preset: 'warm' }, after: { preset: 'warm', exposure: 0.3 } });
    expect(beforeAfter(h, h.steps[0]!.id)).toEqual({ before: null, after: { preset: 'warm' } });
    expect(beforeAfter(h, 'nope')).toBeNull();
  });

  it('a setting taken off is a null in the patch', () => {
    expect(diffLooks({ exposure: 0.3, contrast: 0.1 }, { contrast: 0.1 })).toEqual({ exposure: null });
  });

  it('keeps at most MAX_STEPS steps by joining the oldest', () => {
    let h = empty;
    for (let i = 1; i <= MAX_STEPS + 5; i++) {
      h = recordLook(h, { exposure: i / 1000 }, T0 + i * 10_000);
    }
    expect(h.steps.length).toBeLessThanOrEqual(MAX_STEPS);
    expect(h.steps[0]!.kind).toBe('legacy');
    expect(lookAt(h)).toEqual({ exposure: (MAX_STEPS + 5) / 1000 });
  });

  it('labels the steps in words', () => {
    expect(stepLabel({ kind: 'legacy', params: {} })).toBeTruthy();
    expect(stepLabel({ kind: 'curve', params: { curve: null } })).toBeTruthy();
    expect(stepLabel({ kind: 'filter', params: { preset: 'none' } })).toBeTruthy();
  });
});

describe('after a round trip through the server (R1-5)', () => {
  // the look as the app builds it (nulls, its own key order) and as the server sends it back (no nulls, the order of the C# record)
  const appErase = { erase: [{ id: 'e1', mask: { kind: 'brush', grow: null, points: [[0.1, 0.2]], radius: 0.05 }, quality: 'standard', seed: null }] };
  const serverErase = { erase: [{ quality: 'standard', id: 'e1', mask: { radius: 0.05, kind: 'brush', points: [[0.1, 0.2]] } }] };
  const appMask = { masks: [{ id: 'm1', kind: 'radial', cx: 0.5, cy: 0.5, rx: 0.2, ry: 0.2, feather: 0.3, exposure: 0.4, invert: false, grow: null }] };
  const serverMask = { masks: [{ kind: 'radial', id: 'm1', invert: false, cx: 0.5, cy: 0.5, rx: 0.2, ry: 0.2, exposure: 0.4, feather: 0.3 }] };
  const appSpots = { spots: [{ x: 0.1, y: 0.1, r: 0.01, source: null }] };
  const serverSpots = { spots: [{ r: 0.01, y: 0.1, x: 0.1 }] };
  const appFrame = { frame: { kind: 'polaroid', caption: null, color: '#fff' } };
  const serverFrame = { frame: { color: '#fff', kind: 'polaroid' } };

  it.each([
    ['erase', appErase, serverErase],
    ['masks', appMask, serverMask],
    ['spots', appSpots, serverSpots],
    ['frame', appFrame, serverFrame],
  ])('a filter after reopening is «Filtro», not «Varios retoques», with %s already there', (_label, app, server) => {
    const h = recordLook(empty, app as never, T0);
    const next = recordLook(h, { ...(server as object), preset: 'sepia' } as never, T0 + 60_000);
    expect(next.steps).toHaveLength(2);
    expect(next.steps[1]!.kind).toBe('filter');
    expect(next.steps[1]!.params).toEqual({ preset: 'sepia' });
    // and the same look in the other shape is no step at all
    expect(recordLook(h, server as never, T0 + 60_000)).toBe(h);
  });
});

describe('projects made before the history', () => {
  it('a photo with a look and no stack starts from one step «Retoques anteriores»', () => {
    const h = historyOf({ contrast: 0.2, preset: 'warm' }, undefined);
    expect(h.steps).toHaveLength(1);
    expect(h.steps[0]!.kind).toBe('legacy');
    expect(h.position).toBe(1);
    expect(lookAt(h)).toEqual({ contrast: 0.2, preset: 'warm' });
    // the same photo gives the same step every time
    expect(historyOf({ contrast: 0.2, preset: 'warm' }, undefined).steps[0]!.id).toBe(h.steps[0]!.id);
  });

  it('a photo with nothing has an empty stack', () => {
    expect(historyOf(null, null)).toEqual({ steps: [], position: 0 });
  });

  it('a stored stack is read as it is, with a position kept in range', () => {
    const stored = recordLook(empty, { exposure: 0.2 }, T0);
    expect(historyOf({ exposure: 0.2 }, stored)).toEqual(stored);
    expect(historyOf(null, { ...stored, position: 9 }).position).toBe(1);
  });

  it('the first retouch of an old photo keeps its old look as the first step', () => {
    const before = project([photo('a', { look: { contrast: 0.2 } })]);
    const after = recordRetouches(before, setClipLooks(before, ['a'], () => ({ contrast: 0.2, exposure: 0.3 })), T0);
    const h = clipOf(after, 'a').retouches!;
    expect(h.steps.map((s) => s.kind)).toEqual(['legacy', 'adjust']);
    expect(undoStep(h).look).toEqual({ contrast: 0.2 });
  });
});

describe('recording from the session', () => {
  it('records the change of a photo and leaves the others alone', () => {
    const before = project([photo('a'), photo('b')]);
    const after = recordRetouches(before, setClipLooks(before, ['a'], () => ({ preset: 'warm' })), T0);
    expect(clipOf(after, 'a').retouches?.steps).toHaveLength(1);
    expect(clipOf(after, 'b').retouches).toBeUndefined();
  });

  it('an edit that does not touch the photos gives back the same project', () => {
    const before = project([photo('a')]);
    const next = { ...before, name: 'q' };
    expect(recordRetouches(before, next, T0)).toBe(next);
  });

  it('setRetouches moves the look and the stack together, and the next record does not add a step', () => {
    let p = project([photo('a')]);
    p = recordRetouches(p, setClipLooks(p, ['a'], () => ({ preset: 'warm' })), T0);
    p = recordRetouches(p, setClipLooks(p, ['a'], () => ({ preset: 'warm', exposure: 0.3 })), T0 + 10_000);
    const h = clipOf(p, 'a').retouches!;
    const undone = setRetouches(p, 'a', undoStep(h));
    const recorded = recordRetouches(p, undone, T0 + 20_000);
    expect(clipOf(recorded, 'a').look).toEqual({ preset: 'warm' });
    expect(clipOf(recorded, 'a').retouches).toEqual({ steps: h.steps, position: 1 });
  });

  it('survives a round trip through JSON (the project file)', () => {
    let p = project([photo('a')]);
    p = recordRetouches(p, setClipLooks(p, ['a'], () => ({ preset: 'warm', contrast: 0.25, exposure: -0.1 })), T0);
    const back = JSON.parse(JSON.stringify(p)) as Project;
    const h = historyOf(clipOf(back, 'a').look, clipOf(back, 'a').retouches);
    expect(lookAt(h)).toEqual(clipOf(back, 'a').look);
    expect(h.steps[0]!.at).toBe(new Date(T0).toISOString());
  });
});
