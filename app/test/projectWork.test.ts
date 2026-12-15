import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { cancellable, changeProject } from '../src/lib/projectWork';
import type { Session } from '../src/lib/session';
import type { Project } from '../src/lib/types';
import { beginWorking, shownWorking, WORKING_DELAY_MS, WORKING_MIN_MS } from '../src/lib/working';

beforeEach(() => void vi.useFakeTimers());
afterEach(() => {
  vi.runAllTimers();
  vi.useRealTimers();
});

const before = { name: 'before' } as Project;
const after = { name: 'after' } as Project;

/** A session whose preview takes `previewMs` to get a film it adopts. */
function fakeSession(previewMs: number): { session: Session; adopted: [Project, Project | undefined][] } {
  const adopted: [Project, Project | undefined][] = [];
  const session = {
    current: () => before,
    adopt: (project: Project, base?: Project) => {
      adopted.push([project, base]);
      const notice = beginWorking({ title: 'applying' }, 'edit');
      setTimeout(notice.end, previewMs);
    },
  } as unknown as Session;
  return { session, adopted };
}

describe('an operation of the server that changes the film', () => {
  it('says what it does until the preview has the change, as one wait, and keeps the project it worked on', async () => {
    const { session, adopted } = fakeSession(600);
    const work = changeProject(session, { title: 'looking' }, async () => {
      await new Promise((r) => setTimeout(r, 1000));
      return after;
    });
    await vi.advanceTimersByTimeAsync(WORKING_DELAY_MS);
    expect(shownWorking()?.title).toBe('looking');
    await vi.advanceTimersByTimeAsync(1000 - WORKING_DELAY_MS);
    expect(await work).toBe(after);
    expect(adopted).toEqual([[after, before]]);
    expect(shownWorking()?.title).toBe('applying');
    await vi.advanceTimersByTimeAsync(600 + WORKING_MIN_MS);
    expect(shownWorking()).toBeNull();
  });

  it('can be cancelled from the notice, and then the film stays as it was', async () => {
    const { session, adopted } = fakeSession(0);
    let stop: (e: Error) => void = () => undefined;
    const cancel = vi.fn(() => stop(new Error('cancelled')));
    const promise = new Promise<Project>((_resolve, reject) => {
      stop = reject;
    });
    const work = changeProject(session, { title: 'looking' }, (_base, notice) => cancellable(notice, { promise, cancel }));
    const failed = expect(work).rejects.toThrow('cancelled');
    await vi.advanceTimersByTimeAsync(WORKING_DELAY_MS);
    shownWorking()?.onCancel?.();
    await failed;
    expect(cancel).toHaveBeenCalledOnce();
    expect(adopted).toEqual([]);
  });
});
