import { describe, expect, it } from 'vitest';
import { createStemRunner, type StemWork } from '../src/lib/stemRuns';
import type { CallHandle } from '../src/lib/rpc';
import type { Clip, Project } from '../src/lib/types';

const video = (id: string, inPoint: number, separation: Clip['separation'] = { voices: 1, music: 0, noise: 1 }): Clip =>
  ({ id, kind: 'video', source: `/v/${id}.mp4`, sourceWidth: 100, sourceHeight: 100, in: inPoint, duration: 4, hasAudio: true, volume: 1, separation }) as unknown as Clip;

const projectOf = (...clips: Clip[]): Project => ({ films: [{ tracks: { visual: clips, audio: [] } }] }) as unknown as Project;

interface Call {
  clip: Clip;
  cancelled: boolean;
  finish: (cached: boolean) => void;
  fail: (e: unknown) => void;
}

function harness() {
  const calls: Call[] = [];
  const work: Record<string, StemWork | null> = {};
  let made = 0;
  const runner = createStemRunner({
    start: (clip) => {
      let resolve!: (v: { cached: boolean }) => void;
      let reject!: (e: unknown) => void;
      const promise = new Promise<{ cached: boolean }>((res, rej) => {
        resolve = res;
        reject = rej;
      });
      const call: Call = { clip, cancelled: false, finish: (cached) => resolve({ cached }), fail: reject };
      calls.push(call);
      const handle: CallHandle<{ cached: boolean }> = {
        promise,
        cancel: () => {
          call.cancelled = true;
          reject(Object.assign(new Error('cancelled'), { code: -32800, cancelled: true }));
        },
      };
      return handle;
    },
    onWork: (id, w) => {
      work[id] = w;
    },
    onMade: () => {
      made++;
    },
  });
  return { runner, calls, work, made: () => made };
}

describe('stem runner', () => {
  it('starts the scenes that ask for separation, whichever is selected, and refreshes the sound when stems were made', async () => {
    const h = harness();
    h.runner.sync(projectOf(video('a', 0), video('b', 10), video('c', 0, null)));
    expect(h.calls.map((c) => c.clip.id)).toEqual(['a', 'b']);
    expect(h.work.a).toEqual({ state: 'working', fraction: 0 });
    h.calls[0]!.finish(false);
    h.calls[1]!.finish(true);
    await Promise.resolve();
    await Promise.resolve();
    expect(h.work.a).toEqual({ state: 'ready' });
    expect(h.made()).toBe(1);
  });

  it('does not start the same stretch twice and cancels the old run when the key changes', () => {
    const h = harness();
    h.runner.sync(projectOf(video('a', 0)));
    h.runner.sync(projectOf(video('a', 0, { voices: 1, music: 0.5, noise: 1 })));
    expect(h.calls).toHaveLength(1);
    h.runner.sync(projectOf(video('a', 3)));
    expect(h.calls).toHaveLength(2);
    expect(h.calls[0]!.cancelled).toBe(true);
    expect(h.calls[1]!.cancelled).toBe(false);
  });

  it('cancels a run whose scene stopped asking and forgets it', () => {
    const h = harness();
    h.runner.sync(projectOf(video('a', 0)));
    h.runner.sync(projectOf(video('a', 0, null)));
    expect(h.calls[0]!.cancelled).toBe(true);
    expect(h.work.a).toBeNull();
  });
});
