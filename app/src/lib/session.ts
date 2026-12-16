import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import { pushHistory, redoHistory, replacePresent, startHistory, undoHistory, type History } from './edit';
import { merge3 } from './merge';
import { relocateHistory } from './relocate';
import { recordRetouches } from './retouchHistory';
import { flushProject, isPackagePath, restoredHistory, savedHistory, type SaveRefs, writeProject } from './projectFile';
import { errorCode } from './errors';
import { t } from './i18n';
import { useModelFeature } from './modelFeatures';
import { errorMessage, isCancelled, rpc, type CallHandle } from './rpc';
import { createStemRunner, type StemRunner, type StemWork } from './stemRuns';
import { beginWorking, WORKING_DELAY_SEEN_MS } from './working';
import type { EditReply, Loaded, PreviewReply, Project, Timing } from './types';

export type SaveState = 'saved' | 'working' | 'saving' | 'error';

export interface UpdateOptions {
  /** Visible seconds per clip id (null unlocks the length). */
  durations?: Record<string, number | null>;
  shuffleTransitions?: number;
  style?: string;
  /** Film theme to apply first (`none` takes the current one off). */
  theme?: string;
  /** Fit the film to its music once, even when the fit mode is off («Ajustar a la música»). */
  fitNow?: boolean;
}

/** `fitNow` on a retime: the same one-off fit as in `UpdateOptions`. */
/** `quiet` on a `none` step: the change only touches a setting that nothing on screen shows, so the preview is not prepared again (it is just saved). */
export type ServerStep = { kind: 'none'; quiet?: boolean } | { kind: 'update'; options?: UpdateOptions } | { kind: 'retime'; timing: Timing; fitNow?: boolean };

export function hasOptions(options: UpdateOptions | undefined): boolean {
  return !!options && Object.values(options).some((v) => v !== undefined);
}

/**
 * Joins what two edits ask of the server, so a quick second edit never drops what the first one needed: an update wins over a retime
 * (the timing is already in the project and `project.update` fits it too) and over nothing; options are merged, the later edit winning.
 */
export function mergeSteps(a: ServerStep | null, b: ServerStep): ServerStep {
  if (!a || a.kind === 'none') {
    return b;
  }
  if (b.kind === 'none') {
    return a;
  }
  if (a.kind === 'retime' && b.kind === 'retime') {
    return a.fitNow || b.fitNow ? { ...b, fitNow: true } : b;
  }
  const oa = a.kind === 'update' ? (a.options ?? {}) : {};
  const ob = b.kind === 'update' ? (b.options ?? {}) : {};
  const options: UpdateOptions = {};
  if (oa.durations || ob.durations) {
    options.durations = { ...(oa.durations ?? {}), ...(ob.durations ?? {}) };
  }
  const last = <K extends keyof UpdateOptions>(k: K): void => {
    const v = ob[k] !== undefined ? ob[k] : oa[k];
    if (v !== undefined) {
      options[k] = v;
    }
  };
  last('shuffleTransitions');
  last('style');
  last('theme');
  if ((a.kind === 'retime' ? a.fitNow : oa.fitNow) || (b.kind === 'retime' ? b.fitNow : ob.fitNow)) {
    options.fitNow = true;
  }
  return hasOptions(options) ? { kind: 'update', options } : { kind: 'update' };
}

/** Plain reason for a failed save (the server speaks English). */
export function saveErrorText(error: unknown): string {
  const code = errorCode(error);
  if (code === 'cannot-write') {
    return t('editor.save.noPermission');
  }
  if (code === 'folder-missing') {
    return t('editor.save.folderMissing');
  }
  if (code === 'disk-full') {
    return t('editor.save.diskFull');
  }
  const text = errorMessage(error);
  if (/access to the path .* is denied|permission denied|unauthorized|read-only/i.test(text)) {
    return t('editor.save.noPermission');
  }
  if (/could not find (a part of )?the path|no such file or directory|directory.*not found/i.test(text)) {
    return t('editor.save.folderMissing');
  }
  if (/no space left|disk full|not enough space/i.test(text)) {
    return t('editor.save.diskFull');
  }
  return text;
}

export interface Session {
  project: Project;
  preview: PreviewReply;
  /** Grows with every new preview, so the player knows when to start over. */
  version: number;
  saveState: SaveState;
  /** True while a new music mix is being built; the preview keeps playing the previous one. */
  audioUpdating: boolean;
  /** Photos being restored or colourised in the background: the preview shows them as they are until they are ready (0 = none). */
  photosProcessing: number;
  path: string | null;
  canUndo: boolean;
  canRedo: boolean;
  /** Applies an edit: the UI changes at once, the server fits the film around it and the preview follows. */
  edit: (change: (p: Project) => Project, step?: ServerStep) => void;
  undo: () => void;
  redo: () => void;
  /** Saves now; true when it was written. */
  saveNow: () => Promise<boolean>;
  /**
   * Saves a copy of the film as a `.muninn` somewhere else, with its undo history and, if asked, its photos, videos and songs inside (to take it to
   * another computer). The editor goes on working on its own file.
   */
  saveCopy: (target: string, includeMedia: boolean, onProgress?: (done: number, total: number) => void) => CallHandle<unknown>;
  /**
   * Takes a project that came from the server (e.g. after adding photos). `base` is the project the server worked on: edits made while
   * it was busy are kept (the server's changes are merged on top of them) instead of being overwritten.
   */
  adopt: (project: Project, base?: Project) => void;
  /**
   * Files that were missing have been found (old path → new path): the whole history points at them, with no step to undo (undoing would lose
   * them again), and the preview is made anew. Also with nothing to change, when the files are back where they were.
   */
  relocate: (found: Record<string, string>) => void;
  /** The newest project, including edits not rendered yet (use it as the base of a server call). */
  current: () => Project;
  /** An undo for a toast: it undoes only while nothing else has changed since, so an old toast never undoes something else. */
  undoAction: () => () => void;
  /** Saves what the person did at once, without waiting for the server to fit it; true when everything is on disk. */
  flush: () => Promise<boolean>;
  /** Builds the sound of the preview again for the present project (used when the stems of «Separar sonido» have just been made); the picture and the playhead stay. */
  refreshAudio: () => void;
  /** «Separar sonido» of every scene that asks for it, by scene id (made in the background whichever scene is selected). */
  stems: Record<string, StemWork>;
  /** Cancels the separation that is running for a scene. */
  cancelStems: (clipId: string) => void;
}

/** A change that takes longer than this can be cancelled from its notice. */
export const WAY_OUT_MS = 3000;

let openEditorFlush: (() => Promise<boolean>) | null = null;

/**
 * Writes what the person did when something is not on disk yet (`dirty`), without waiting for the server; true when everything is saved.
 * A save already running is chained before this one (see `persist`), so the newest present is what stays on disk.
 */
export async function flushPresent(dirty: { current: boolean }, save: () => Promise<void>, failed: (e: unknown) => void): Promise<boolean> {
  // The present can change while it is written (the server's fitted copy of the same edit replaces it): then the newer one is written too.
  for (let attempt = 0; attempt < 3 && dirty.current; attempt++) {
    try {
      await save();
    } catch (e) {
      failed(e);
      return false;
    }
  }
  return !dirty.current;
}

/** Wraps an action of the session so that it does nothing once the editor is gone (a late answer must never edit or save a project nobody has open). */
export function whenOpen<A extends unknown[]>(closed: { current: boolean }, action: (...args: A) => void): (...args: A) => void {
  return (...args: A) => {
    if (!closed.current) {
      action(...args);
    }
  };
}

/** Saves the project open in the editor (if any) as it is now. True when there is nothing left unsaved. */
export function flushEditor(): Promise<boolean> {
  return openEditorFlush ? openEditorFlush() : Promise.resolve(true);
}

/** Edit history, live preview and autosave of the project that is open in the editor. */
export function useSession(initial: Loaded, onSaved: (path: string, name: string) => void): Session {
  // A `.muninn` brings back the undo steps it was closed with.
  const [history, setHistory] = useState<History<Project>>(() => (initial.history ? restoredHistory(initial.project, initial.history) : startHistory(initial.project)));
  const historyRef = useRef(history);
  const [preview, setPreview] = useState<PreviewReply>(initial.preview);
  const [version, setVersion] = useState(0);
  const [saveState, setSaveState] = useState<SaveState>('saved');
  const [audioUpdating, setAudioUpdating] = useState(false);
  const audioSequence = useRef(0);
  const audioJob = useRef<CallHandle<unknown> | null>(null);
  const [photosProcessing, setPhotosProcessing] = useState(0);
  const photoSequence = useRef(0);
  const photoJob = useRef<CallHandle<unknown> | null>(null);
  const [path, setPath] = useState<string | null>(initial.path);
  const pathRef = useRef(initial.path);
  const sequence = useRef(0);
  const running = useRef<CallHandle<unknown> | null>(null);
  const onSavedRef = useRef(onSaved);
  onSavedRef.current = onSaved;
  /** What the server still has to do for the present (edits superseded before their answer came are merged in here). */
  const pending = useRef<ServerStep | null>(null);
  /** The last history the server had fitted, to go back to when the pending edits fail. */
  const lastGood = useRef<History<Project> | null>(null);
  /** History entries the server never fitted, with the step they still need (undo or redo to one of them fits it then). */
  const unfitted = useRef(new WeakMap<Project, ServerStep>());
  /** Sequence of the settle that is running (0 = none). */
  const activeSettle = useRef(0);
  /** Something changed that is not on disk yet. */
  const dirty = useRef(false);
  /** When the undo history last went to disk with a save (null: not yet), and whether it changed since. */
  const historySentAt = useRef<number | null>(null);
  const historyStale = useRef(false);
  /** An automatic save left objects removed from videos out of the `.muninn` (they wait in the cache): closing and Ctrl+S pack them. */
  const resultsLeftOut = useRef(false);
  // the file the film was opened from or last written to («Guardar en otro sitio» takes from it what is only inside it)
  const savedTo = useRef(initial.path);
  const saveRefs = useMemo<SaveRefs>(
    () => ({ path: pathRef, savedTo, history: historyRef, historySentAt, historyStale, resultsLeftOut, dirty }),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  );
  /** Grows with every change of the project (edit, undo, redo, adopt). */
  const revision = useRef(0);
  const saveChain = useRef<Promise<void>>(Promise.resolve());
  const saveSequence = useRef(0);
  /** The editor is gone: late answers (an automatic trim, a search) must not edit or save this project any more. */
  const closed = useRef(false);

  // «Separar sonido»: the stems of every scene that asks for them are made after each settle (not only for the scene that is selected), so the
  // preview mix follows the same rule as the export; when they are made the sound of the preview is built again.
  const separationReady = useModelFeature('sound-separation');
  const [stems, setStems] = useState<Record<string, StemWork>>({});
  const refreshAudioRef = useRef<() => void>(() => undefined);
  const stemRunner = useRef<StemRunner | null>(null);
  stemRunner.current ??= createStemRunner({
    start: (clip, onProgress) => rpc<{ cached: boolean }>('sound.separate', { clip }, onProgress),
    onWork: (id, work) =>
      setStems((old) => {
        if (work === null) {
          const { [id]: _gone, ...rest } = old;
          return rest;
        }
        return { ...old, [id]: work };
      }),
    onMade: () => refreshAudioRef.current(),
  });

  const setPresentHistory = useCallback((h: History<Project>) => {
    if (h.past !== historyRef.current.past || h.future !== historyRef.current.future) {
      historyStale.current = true;
    }
    historyRef.current = h;
    setHistory(h);
  }, []);

  /** Waits for the background processing of restored / colourised photos, then asks for the preview again: those clips then play with the finished picture. */
  const watchPhotos = useCallback((reply: PreviewReply): void => {
    photoJob.current?.cancel();
    const mine = ++photoSequence.current;
    if (!reply.photosPending) {
      setPhotosProcessing(0);
      return;
    }
    setPhotosProcessing(reply.photosCount ?? 1);
    const job = rpc<{ done: boolean; failed: number }>('preview.photos', { token: reply.photosPending });
    photoJob.current = job;
    void job.promise
      .then(async (result) => {
        if (mine !== photoSequence.current) {
          return;
        }
        const fresh = await rpc<PreviewReply>('preview.prepare', { project: historyRef.current.present, width: 960, deferAudio: true }).promise;
        if (mine !== photoSequence.current) {
          return;
        }
        setPreview((old) => ({ ...fresh, audio: fresh.audio ?? old.audio }));
        setVersion((v) => v + 1);
        setPhotosProcessing(0);
        if (result.failed > 0) {
          toast.error(t('editor.session.processFailed', { count: result.failed }), { description: t('editor.session.processFailedHint') });
        }
      })
      .catch((e: unknown) => {
        if (mine === photoSequence.current) {
          setPhotosProcessing(0);
          if (!isCancelled(e)) {
            console.debug('[preview] photos', errorMessage(e));
          }
        }
      });
  }, []);

  // A project that opens with restored or colourised photos starts their processing at once.
  useEffect(() => {
    watchPhotos(initial.preview);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  /**
   * Writes a project to its file. Saves run one after the other (an older one can never land after a newer one), and the badge only says
   * "Guardado" when this was the last save and no edit is still being applied (`owner` is the settle that asked for it, if any).
   */
  const persist = useCallback((project: Project, owner = 0, withHistory = false): Promise<void> => {
    const mine = ++saveSequence.current;
    setSaveState('saving');
    const run = saveChain.current
      .catch(() => undefined)
      .then(async () => {
        // an automatic save leaves the objects removed from videos (hundreds of MB) in the cache: they go into the file when the film closes
        const io = { save: (params: Record<string, unknown>) => rpc('project.save', params).promise, defaultPath: (name: string) => window.muninn.defaultProjectPath(name), pathChosen: setPath };
        const target = await writeProject(io, saveRefs, project, withHistory, Date.now(), t('misc.app.defaultFilmName'));
        onSavedRef.current(target, project.name || t('misc.app.defaultFilmName'));
      });
    saveChain.current = run;
    return run.then(() => {
      if (mine === saveSequence.current && (activeSettle.current === 0 || activeSettle.current === owner)) {
        setSaveState('saved');
      }
    });
  }, []);

  /** A failed save: says why and offers to save the project somewhere else. */
  const saveFailed = useCallback(
    (e: unknown) => {
      setSaveState('error');
      toast.error(t('editor.session.saveFailed'), {
        description: saveErrorText(e),
        action: {
          label: t('editor.session.saveElsewhere'),
          onClick: () => {
            const project = historyRef.current.present;
            void window.muninn.pickProjectSavePath(project.name || t('misc.app.defaultFilmName')).then((target) => {
              if (!target) {
                return;
              }
              pathRef.current = target;
              setPath(target);
              persist(historyRef.current.present).catch((err: unknown) => {
                setSaveState('error');
                toast.error(t('editor.session.saveFailed'), { description: saveErrorText(err) });
              });
            });
          },
        },
      });
    },
    [persist],
  );

  // A new film gets its project file right away (the name comes from the film), so nothing is lost.
  useEffect(() => {
    if (!pathRef.current) {
      void persist(historyRef.current.present).catch(saveFailed);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  /** Waits for a mix that the server builds in the background (`pending` is its path) and swaps it into the preview; null when there is nothing to wait for. */
  const followAudio = useCallback((pendingMix: string | null): void => {
    audioJob.current?.cancel();
    const myAudio = ++audioSequence.current;
    if (!pendingMix) {
      setAudioUpdating(false);
      return;
    }
    setAudioUpdating(true);
    const job = rpc<{ audio: string }>('preview.audio', { path: pendingMix });
    audioJob.current = job;
    void job.promise
      .then((r) => {
        if (myAudio === audioSequence.current) {
          setPreview((p) => ({ ...p, audio: r.audio }));
          setAudioUpdating(false);
        }
      })
      .catch((e: unknown) => {
        if (myAudio === audioSequence.current) {
          setAudioUpdating(false);
          if (!isCancelled(e)) {
            toast.error(t('editor.session.musicFailed'), { description: errorMessage(e) });
          }
        }
      });
  }, []);

  // A project that opens before its music mix exists (a long film: the mix takes minutes) shows the picture at once and the sound arrives when it is ready.
  useEffect(() => {
    if (!initial.preview.audio && initial.preview.audioPending) {
      followAudio(initial.preview.audioPending);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  /** The film's sound is built again for the newest project, without touching the picture: what the mix reads (the stems of a scene) changed on disk. */
  const refreshAudio = useCallback((): void => {
    const mine = sequence.current;
    void rpc<PreviewReply>('preview.prepare', { project: historyRef.current.present, width: 960, deferAudio: true })
      .promise.then((fresh) => {
        if (mine !== sequence.current) {
          return;
        }
        if (fresh.audioPending) {
          followAudio(fresh.audioPending);
        } else if (fresh.audio) {
          const audio = fresh.audio;
          setPreview((old) => ({ ...old, audio }));
        }
      })
      .catch((e: unknown) => {
        if (!isCancelled(e)) {
          console.debug('[preview] audio refresh', errorMessage(e));
        }
      });
  }, [followAudio]);

  refreshAudioRef.current = refreshAudio;

  // Looks for scenes that need stems at the start and after every settle (`version` grows with each one).
  useEffect(() => {
    if (separationReady === true) {
      stemRunner.current?.sync(historyRef.current.present);
    }
  }, [separationReady, version]);

  const cancelStems = useCallback((clipId: string): void => stemRunner.current?.cancel(clipId), []);

  /**
   * Brings the present to the server: runs what is still pending on the newest project (a quick second edit restarts this with both
   * edits' needs merged), prepares the preview and saves. Only the newest settle applies its answer.
   */
  const giveUpRef = useRef<(back: History<Project>) => void>(() => undefined);
  const settleNow = useCallback(async (): Promise<void> => {
    const mine = ++sequence.current;
    activeSettle.current = mine;
    running.current?.cancel();
    running.current = null;
    setSaveState('working');
    // ends when the film with the change is on screen (saving it goes on quietly), and when a newer edit takes over
    const notice = beginWorking({ title: t('common.applyingChange') }, 'edit', (pending.current?.kind ?? 'none') === 'none' ? WORKING_DELAY_SEEN_MS : undefined);
    // Some changes take minutes to be ready (slow motion with AI without a graphics card): then the person sees how far it is and can change their mind.
    const back = lastGood.current;
    const wayOut = setTimeout(() => {
      if (back && mine === sequence.current) {
        notice.update({ onCancel: () => mine === sequence.current && giveUpRef.current(back) });
      }
    }, WAY_OUT_MS);
    const stopListening = window.muninn.onEvent((event) => {
      if (event.method === 'rife.progress' && mine === sequence.current) {
        notice.update({ detail: t('tools.video.rifeProgressLabel'), done: Math.min(1, Number(event.params.fraction)), total: 1 });
      }
    });
    const t0 = performance.now();
    const next = historyRef.current.present;
    const step = pending.current ?? { kind: 'none' };
    let project = next;
    try {
      if (step.kind !== 'none') {
        const handle =
          step.kind === 'update'
            ? rpc<EditReply>('project.update', { project: next, includePlan: false, ...(step.options ?? {}) })
            : rpc<EditReply>('project.retime', { project: next, timing: step.timing, includePlan: false, ...(step.fitNow ? { fitNow: true } : {}) });
        running.current = handle;
        project = (await handle.promise).project;
        if (mine !== sequence.current) {
          return;
        }
      }
      const t1 = performance.now();
      // The picture is ready first; a new music mix (6-15 s) is built in the background and the preview plays the previous mix meanwhile.
      const prep = rpc<PreviewReply>('preview.prepare', { project, width: 960, deferAudio: true });
      running.current = prep;
      const fresh = await prep.promise;
      if (mine !== sequence.current) {
        return;
      }
      running.current = null;
      pending.current = null;
      lastGood.current = null;
      setPresentHistory(replacePresent(historyRef.current, project));
      const audioPending = fresh.audioPending ?? null;
      setPreview((old) => (audioPending ? { ...fresh, audio: old.audio } : fresh));
      setVersion((v) => v + 1);
      watchPhotos(fresh);
      followAudio(audioPending);
      notice.end();
      const t2 = performance.now();
      try {
        await persist(project, mine);
      } catch (e) {
        if (mine === sequence.current) {
          saveFailed(e);
        }
        return;
      }
      console.debug(`[perf] update ${Math.round(t1 - t0)} ms, preview ${Math.round(t2 - t1)} ms, save ${Math.round(performance.now() - t2)} ms`);
    } catch (e) {
      if (isCancelled(e) || mine !== sequence.current) {
        return;
      }
      running.current = null;
      pending.current = null;
      lastGood.current = null;
      if (back) {
        setPresentHistory(back);
      }
      setSaveState('error');
      toast.error(t('editor.session.changeFailed'), { description: errorMessage(e) });
    } finally {
      clearTimeout(wayOut);
      stopListening();
      notice.end();
      if (activeSettle.current === mine) {
        activeSettle.current = 0;
      }
    }
  }, [persist, saveFailed, watchPhotos, followAudio, setPresentHistory]);

  const settle = useCallback((): void => {
    void settleNow();
  }, [settleNow]);

  // «Cancelar» of a change that is taking long: the film goes back to how it was before it.
  giveUpRef.current = (back) => {
    sequence.current++;
    running.current?.cancel();
    running.current = null;
    pending.current = null;
    lastGood.current = null;
    setPresentHistory(back);
    revision.current++;
    dirty.current = true;
    settle();
  };

  /** A new present: one undo step, with what the server still has to do for it. */
  const change = useCallback(
    (next: Project, step: ServerStep) => {
      const before = historyRef.current;
      if (step.kind === 'none' && step.quiet && !pending.current && activeSettle.current === 0) {
        setPresentHistory(pushHistory(before, next));
        revision.current++;
        dirty.current = true;
        void persist(next).catch(saveFailed);
        return;
      }
      if (!pending.current) {
        // First change the server has not answered yet: where to go back to if applying it fails.
        lastGood.current = before;
      }
      const merged = mergeSteps(pending.current, step);
      pending.current = merged;
      if (merged.kind !== 'none') {
        unfitted.current.set(next, merged);
      }
      setPresentHistory(pushHistory(before, next));
      revision.current++;
      dirty.current = true;
      settle();
    },
    [settle, setPresentHistory, persist, saveFailed],
  );

  const edit = useCallback(
    whenOpen(closed, (fn: (p: Project) => Project, step: ServerStep = { kind: 'update' }) => {
      const present = historyRef.current.present;
      let next = fn(present);
      if (next === present) {
        // Nothing changed in the project itself: only an edit that asks the server for something (e.g. new transitions) goes on.
        if (step.kind === 'none' || (step.kind === 'update' && !hasOptions(step.options))) {
          return;
        }
        next = { ...present };
      }
      // every change of a photo's look becomes a step of its «Historial de retoques»
      change(recordRetouches(present, next), step);
    }),
    [change],
  );

  const restore = useCallback(
    (to: History<Project>) => {
      const previous = historyRef.current;
      if (to === previous) {
        // Nothing to undo or redo: keep the preview (and the playback) as it is.
        return;
      }
      pending.current = unfitted.current.get(to.present) ?? { kind: 'none' };
      lastGood.current = previous;
      setPresentHistory(to);
      revision.current++;
      dirty.current = true;
      settle();
    },
    [settle, setPresentHistory],
  );

  const undo = useCallback(() => restore(undoHistory(historyRef.current)), [restore]);
  const redo = useCallback(() => restore(redoHistory(historyRef.current)), [restore]);

  const adopt = useCallback(
    whenOpen(closed, (project: Project, base?: Project) => {
      const present = historyRef.current.present;
      if (base && present !== base) {
        // The user went on editing while the server worked: keep both, and let the server fit the result.
        change(recordRetouches(present, merge3(base, present, project)), { kind: 'update' });
        return;
      }
      change(recordRetouches(present, project), { kind: 'none' });
    }),
    [change],
  );

  const relocate = useCallback(
    whenOpen(closed, (found: Record<string, string>) => {
      const before = historyRef.current;
      const after = relocateHistory(before, found);
      // the steps the server has not fitted yet still need it
      const steps = (h: History<Project>): Project[] => [...h.past, h.present, ...h.future];
      const moved = steps(after);
      steps(before).forEach((p, i) => {
        const step = unfitted.current.get(p);
        if (step) {
          unfitted.current.set(moved[i]!, step);
        }
      });
      if (lastGood.current) {
        lastGood.current = relocateHistory(lastGood.current, found);
      }
      setPresentHistory(after);
      dirty.current = true;
      settle();
    }),
    [settle, setPresentHistory],
  );

  const current = useCallback(() => historyRef.current.present, []);

  const undoAction = useCallback(() => {
    const at = revision.current;
    return () => {
      if (closed.current) {
        return;
      }
      if (revision.current === at) {
        undo();
      } else {
        toast(t('editor.session.otherChanges'), { description: t('editor.session.otherChangesHint') });
      }
    };
  }, [undo]);

  const saveNow = useCallback(async (): Promise<boolean> => {
    try {
      // Ctrl+S writes everything: the undo history and the objects removed from videos too
      await persist(historyRef.current.present, 0, true);
      return true;
    } catch (e) {
      saveFailed(e);
      return false;
    }
  }, [persist, saveFailed]);

  const flush = useCallback(async (): Promise<boolean> => {
    // The present goes to disk at once, as it is: a settle only saves after the server has fitted the edit and prepared the preview, which
    // can take long (new proxies for a long video, hundreds of photos), and closing the window must not wait for that or lose the edit.
    // Also when only the undo history (it goes once a minute) or the objects removed from videos (automatic saves leave them in the cache) are not
    // in the file yet: they are written now, so closing keeps every step and every slow result.
    return flushProject(saveRefs, () => persist(historyRef.current.present, 0, true), saveFailed);
  }, [persist, saveFailed, saveRefs]);

  const saveCopy = useCallback((target: string, includeMedia: boolean, onProgress?: (done: number, total: number) => void): CallHandle<unknown> => {
    // `source`: the copy takes the cover design of this film
    return rpc(
      'project.save',
      { path: target, project: historyRef.current.present, history: savedHistory(historyRef.current), includeMedia, copy: true, source: pathRef.current },
      onProgress ? (p) => onProgress(p.done, p.total) : undefined,
    );
  }, []);

  useEffect(() => {
    openEditorFlush = flush;
    return () => {
      if (openEditorFlush === flush) {
        openEditorFlush = null;
      }
    };
  }, [flush]);

  useEffect(() => {
    closed.current = false;
    return () => {
      closed.current = true;
    };
  }, []);

  useEffect(
    () => () => {
      sequence.current++;
      audioSequence.current++;
      stemRunner.current?.cancelAll();
      running.current?.cancel();
      audioJob.current?.cancel();
      photoJob.current?.cancel();
      // Leaving without a flush (e.g. the editor crashed): at least what the user did is written, even if the server has not fitted it.
      if (dirty.current || historyStale.current) {
        void persist(historyRef.current.present, 0, true).catch(() => undefined);
      }
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  );

  return useMemo(
    () => ({
      project: history.present,
      preview,
      version,
      saveState,
      audioUpdating,
      photosProcessing,
      path,
      canUndo: history.past.length > 0,
      canRedo: history.future.length > 0,
      edit,
      undo,
      redo,
      saveNow,
      saveCopy,
      adopt,
      relocate,
      current,
      undoAction,
      flush,
      refreshAudio,
      stems,
      cancelStems,
    }),
    [history, preview, version, saveState, audioUpdating, photosProcessing, path, edit, undo, redo, saveNow, saveCopy, adopt, relocate, current, undoAction, flush, refreshAudio, stems, cancelStems],
  );
}
