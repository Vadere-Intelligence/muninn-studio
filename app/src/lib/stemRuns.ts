import { canSeparate, separationKey, wantsSeparation } from './soundSeparation';
import { isCancelled, type CallHandle } from './rpc';
import { friendlyError } from './errors';
import type { Clip, Progress, Project } from './types';

/** Where the separation of one scene stands. A scene that has no entry is not asking for it. */
export type StemWork = { state: 'idle' } | { state: 'working'; fraction: number } | { state: 'ready' } | { state: 'failed'; message: string };

export interface StemRunnerOptions {
  /** Starts the engine's separation of this scene's stretch (cached ones answer at once). */
  start: (clip: Clip, onProgress: (p: Progress) => void) => CallHandle<{ cached: boolean }>;
  /** The state of a scene changed (null: it no longer asks for separation). */
  onWork: (clipId: string, work: StemWork | null) => void;
  /** New stems were made: the sound of the preview has to be built again. */
  onMade: () => void;
}

export interface StemRunner {
  /** Looks at the project and starts the separations it needs; one that no longer fits (the trim changed, the scene went away) is cancelled. */
  sync: (project: Project) => void;
  /** The person cancelled the separation of this scene. */
  cancel: (clipId: string) => void;
  cancelAll: () => void;
}

interface Run {
  key: string;
  handle: CallHandle<{ cached: boolean }>;
  alive: boolean;
}

/**
 * Keeps the stems of «Separar sonido» ready for every scene of the film that asks for them, whichever scene is selected, so the preview mix
 * and the export follow the same rule. One run per scene; when its stretch changes the previous run is cancelled, not left to finish.
 */
export function createStemRunner(options: StemRunnerOptions): StemRunner {
  const runs = new Map<string, Run>();

  const stop = (id: string): void => {
    const run = runs.get(id);
    if (run) {
      run.alive = false;
      run.handle.cancel();
      runs.delete(id);
    }
  };

  return {
    sync(project) {
      const wanted = new Map<string, Clip>();
      for (const film of project.films) {
        for (const clip of film.tracks.visual) {
          if (canSeparate(clip) && wantsSeparation(clip)) {
            wanted.set(clip.id, clip);
          }
        }
      }
      for (const id of [...runs.keys()]) {
        const clip = wanted.get(id);
        if (!clip || runs.get(id)?.key !== separationKey(clip)) {
          stop(id);
          if (!clip) {
            options.onWork(id, null);
          }
        }
      }
      for (const [id, clip] of wanted) {
        if (runs.has(id)) {
          continue;
        }
        options.onWork(id, { state: 'working', fraction: 0 });
        const run: Run = {
          key: separationKey(clip),
          alive: true,
          handle: options.start(clip, (p) => {
            if (run.alive && p.task === 'separate' && p.total > 0) {
              options.onWork(id, { state: 'working', fraction: p.done / p.total });
            }
          }),
        };
        runs.set(id, run);
        void run.handle.promise
          .then((r) => {
            if (!run.alive) {
              return;
            }
            options.onWork(id, { state: 'ready' });
            if (!r.cached) {
              options.onMade();
            }
          })
          .catch((e: unknown) => {
            if (!run.alive) {
              return;
            }
            options.onWork(id, isCancelled(e) ? { state: 'idle' } : { state: 'failed', message: friendlyError(e) });
          });
      }
    },
    cancel(clipId) {
      // the run stays registered (as finished) so the next sync does not start it again behind the person's back
      runs.get(clipId)?.handle.cancel();
    },
    cancelAll() {
      for (const id of [...runs.keys()]) {
        stop(id);
      }
    },
  };
}
