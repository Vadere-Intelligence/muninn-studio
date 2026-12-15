// @vitest-environment happy-dom
import * as React from 'react';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useSession, WAY_OUT_MS, type Session } from '../src/lib/session';
import type { Loaded, Project } from '../src/lib/types';
import { shownWorking } from '../src/lib/working';
import { fakeBridge } from './fakeBridge';

const project = { version: 1, name: 'Viaje', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [{ id: 'f', name: 'Viaje', tracks: { visual: [], audio: [] }, chapters: [], timing: {}, excluded: [] }] } as unknown as Project;

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('a change that takes minutes to be ready', () => {
  it('says how far it is and can be cancelled: the film goes back to how it was', async () => {
    vi.useFakeTimers();
    const pass = (ms: number): Promise<void> => act(async () => void (await vi.advanceTimersByTimeAsync(ms)));
    const cancelled: number[] = [];
    const heard = new Set<(e: { method: string; params: unknown }) => void>();
    const pending = new Map<number, (e: Error) => void>();
    const call = (method: string, params: { project: Project }, id: number): Promise<unknown> => {
      if (method === 'project.update') {
        return Promise.resolve({ project: params.project });
      }
      if (method === 'preview.prepare') {
        // the slow one: it only ends when it is cancelled
        return params.project.name === 'Lento' ? new Promise((_, reject) => pending.set(id, reject)) : Promise.resolve({ plan: {}, audio: null, thumbnails: {} });
      }
      return Promise.resolve({});
    };
    const cancel = (id: number): void => {
      cancelled.push(id);
      pending.get(id)?.(Object.assign(new Error('cancelled'), { code: -32800 }));
    };
    const onEvent = (l: (e: { method: string; params: unknown }) => void): (() => void) => {
      heard.add(l);
      return () => heard.delete(l);
    };
    fakeBridge({ call, cancel, onEvent });
    let session!: Session;
    const Holder = (): null => {
      session = useSession({ project, preview: { plan: {}, audio: null, thumbnails: {} }, path: null, request: null } as unknown as Loaded, () => undefined);
      return null;
    };
    const root = createRoot(document.createElement('div'));
    await act(async () => root.render(<Holder />));

    await act(async () => session.edit((p) => ({ ...p, name: 'Lento' })));
    await pass(1000);
    expect(shownWorking()).not.toBeNull();
    expect(shownWorking()!.onCancel ?? null, 'not at once: most changes are ready in a moment').toBeNull();
    heard.forEach((l) => l({ method: 'rife.progress', params: { clipId: 'c', fraction: 0.4 } }));
    expect(shownWorking()).toMatchObject({ done: 0.4, total: 1 });
    await pass(WAY_OUT_MS);
    expect(session.project.name).toBe('Lento');
    await act(async () => shownWorking()!.onCancel!());
    await pass(2000);
    expect(cancelled.length).toBe(1);
    expect(session.project.name).toBe('Viaje');
    expect(shownWorking()).toBeNull();
    await act(async () => root.unmount());
  });
});
