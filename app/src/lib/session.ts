import { useCallback, useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { pushHistory, redoHistory, replacePresent, startHistory, undoHistory, type History } from './edit';
import { errorMessage, isCancelled, rpc, type CallHandle } from './rpc';
import type { EditReply, Loaded, PreviewReply, Project, Timing } from './types';

export type SaveState = 'saved' | 'working' | 'saving' | 'error';

export interface UpdateOptions {
  /** Visible seconds per clip id (null unlocks the length). */
  durations?: Record<string, number | null>;
  shuffleTransitions?: number;
  style?: string;
  /** Film theme to apply first (`none` takes the current one off). */
  theme?: string;
}

export type ServerStep = { kind: 'none' } | { kind: 'update'; options?: UpdateOptions } | { kind: 'retime'; timing: Timing };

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
  saveNow: () => Promise<void>;
  /** Replaces the project with another one that came from the server (e.g. after adding photos). */
  adopt: (project: Project) => void;
}

/** Edit history, live preview and autosave of the project that is open in the editor. */
export function useSession(initial: Loaded, onSaved: (path: string, name: string) => void): Session {
  const [history, setHistory] = useState<History<Project>>(() => startHistory(initial.project));
  const historyRef = useRef(history);
  historyRef.current = history;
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

  useEffect(
    () => () => {
      sequence.current++;
      audioSequence.current++;
      running.current?.cancel();
      audioJob.current?.cancel();
      photoJob.current?.cancel();
    },
    [],
  );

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
          toast.error(result.failed === 1 ? 'No se ha podido procesar una foto' : `No se han podido procesar ${result.failed} fotos`, { description: 'Se muestran como son. Al exportar se vuelve a intentar.' });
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

  const persist = useCallback(async (project: Project): Promise<void> => {
    setSaveState('saving');
    let target = pathRef.current;
    if (!target) {
      target = await window.muninn.defaultProjectPath(project.name || 'Mi película');
      pathRef.current = target;
      setPath(target);
    }
    await rpc('project.save', { path: target, project }).promise;
    onSavedRef.current(target, project.name || 'Mi película');
    setSaveState('saved');
  }, []);

  // A new film gets its project file right away (the name comes from the film), so nothing is lost.
  useEffect(() => {
    if (!pathRef.current) {
      void persist(historyRef.current.present).catch(() => setSaveState('error'));
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  /** Waits for a mix that the server builds in the background (`pending` is its path) and swaps it into the preview; null when there is nothing to wait for. */
  const followAudio = useCallback((pending: string | null): void => {
    audioJob.current?.cancel();
    const myAudio = ++audioSequence.current;
    if (!pending) {
      setAudioUpdating(false);
      return;
    }
    setAudioUpdating(true);
    const job = rpc<{ audio: string }>('preview.audio', { path: pending });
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
            toast.error('No se ha podido actualizar la música', { description: errorMessage(e) });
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

  /** Gets the server's version of a project (optional), prepares its preview and saves it. */
  const settle = useCallback(
    async (next: Project, call: ((p: Project) => CallHandle<EditReply>) | null, onFail: () => void): Promise<void> => {
      const mine = ++sequence.current;
      running.current?.cancel();
      setSaveState('working');
      const t0 = performance.now();
      try {
        let project = next;
        if (call) {
          const handle = call(next);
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
        setHistory((h) => replacePresent(h, project));
        historyRef.current = replacePresent(historyRef.current, project);
        const pending = fresh.audioPending ?? null;
        setPreview((old) => (pending ? { ...fresh, audio: old.audio } : fresh));
        setVersion((v) => v + 1);
        watchPhotos(fresh);
        followAudio(pending);
        const t2 = performance.now();
        await persist(project);
        console.debug(`[perf] update ${Math.round(t1 - t0)} ms, preview ${Math.round(t2 - t1)} ms, save ${Math.round(performance.now() - t2)} ms`);
      } catch (e) {
        if (isCancelled(e) || mine !== sequence.current) {
          return;
        }
        onFail();
        setSaveState('error');
        toast.error('No se ha podido aplicar el cambio', { description: errorMessage(e) });
      }
    },
    [persist, watchPhotos, followAudio],
  );

  const edit = useCallback(
    (change: (p: Project) => Project, step: ServerStep = { kind: 'update' }) => {
      const before = historyRef.current;
      const next = change(before.present);
      if (next === before.present) {
        return;
      }
      const after = pushHistory(before, next);
      historyRef.current = after;
      setHistory(after);
      const call =
        step.kind === 'none'
          ? null
          : step.kind === 'update'
            ? (p: Project) => rpc<EditReply>('project.update', { project: p, includePlan: false, ...(step.options ?? {}) })
            : (p: Project) => rpc<EditReply>('project.retime', { project: p, timing: step.timing, includePlan: false });
      void settle(next, call, () => {
        historyRef.current = before;
        setHistory(before);
      });
    },
    [settle],
  );

  const restore = useCallback(
    (to: History<Project>) => {
      const previous = historyRef.current;
      historyRef.current = to;
      setHistory(to);
      void settle(to.present, null, () => {
        historyRef.current = previous;
        setHistory(previous);
      });
    },
    [settle],
  );

  const undo = useCallback(() => restore(undoHistory(historyRef.current)), [restore]);
  const redo = useCallback(() => restore(redoHistory(historyRef.current)), [restore]);
  const adopt = useCallback(
    (project: Project) => {
      const after = pushHistory(historyRef.current, project);
      historyRef.current = after;
      setHistory(after);
      void settle(project, null, () => undefined);
    },
    [settle],
  );
  const saveNow = useCallback(async () => {
    try {
      await persist(historyRef.current.present);
    } catch (e) {
      setSaveState('error');
      toast.error('No se ha podido guardar', { description: errorMessage(e) });
    }
  }, [persist]);

  return {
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
    adopt,
  };
}
