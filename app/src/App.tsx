import { syncTransitionPrefs } from '@/lib/transitionPrefs';
import { introTitle } from './lib/edit';
import { fullPlaylist } from './lib/fillMusic';
import { arrangeSongs, NEW_MUSIC_FITTED } from './lib/musicEdit';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { ErrorBoundary } from '@/components/ErrorBoundary';
import { Button } from '@/components/ui/button';
import { CleanDialog } from '@/components/CleanDialog';
import { ClosingCard } from '@/components/ClosingCard';
import { QueuePanel } from '@/components/QueuePanel';
import { AppSettings } from '@/components/AppSettings';
import { Toaster } from '@/components/ui/sonner';
import { TooltipProvider } from '@/components/ui/tooltip';
import { busyLabel } from '@/lib/busy';
import { ClosingNotice } from '@/lib/closingNotice';
import { JobsProvider } from '@/lib/jobs';
import { mediaFolderOf } from '@/lib/folders';
import { baseName } from '@/lib/format';
import { lastWins } from '@/lib/lastWins';
import { errorDetails, friendlyError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { rpc } from '@/lib/rpc';
import { flushEditor } from '@/lib/session';
import { makeSection, type SectionSource } from '@/lib/sectionJob';
import { sectionLengths } from '@/lib/sectionInfo';
import { viewOf } from '@/lib/sections';
import { WorkingOverlay } from '@/components/WorkingOverlay';
import { runWorking } from '@/lib/working';
import { useTheme } from '@/lib/theme';
import type { BlankProjectRequest, EditReply, Loaded, NewProjectRequest, PreviewReply, Project, ProjectReply } from '@/lib/types';
import { Check } from '@/screens/Check';
import { Editor } from '@/screens/Editor';
import { Import } from '@/screens/Import';
import { Library } from '@/screens/Library';
import { Loading, type Job } from '@/screens/Loading';
import { Start } from '@/screens/Start';
import type { RecentProject } from '@shared/api';

type Screen = { name: 'check' } | { name: 'start'; prefill?: string | null; prefillSongs?: string[]; prefillTheme?: string | null; /** «+ Sección»: the film the new part is for. */ into?: SectionFor | null } | { name: 'library' } | { name: 'import'; from: 'start' | 'library' } | { name: 'loading'; job: Job; back: string | null; fromName: string; request?: NewProjectRequest; into?: SectionFor } | { name: 'editor'; loaded: Loaded } | { name: 'error'; message: string; details: string };

/** A film that is getting one more section. */
interface SectionFor {
  path: string;
  name: string;
}

/** What the «Recientes» poster needs: the first picture that has a thumbnail, and how long the film is. */
function recentCard(loaded: Loaded | null): { cover: string | null; seconds: number | null } {
  if (!loaded) {
    return { cover: null, seconds: null };
  }
  if (loaded.added) {
    // the pictures at hand are those of the new section: the poster stays as it was
    return { cover: null, seconds: loaded.seconds ? Math.round(loaded.seconds) : null };
  }
  const clips = loaded.project.films[0]?.tracks.visual ?? [];
  const first = clips.find((c) => loaded.preview.thumbnails[c.id]);
  return { cover: first ? (loaded.preview.thumbnails[first.id] ?? null) : null, seconds: Math.round(loaded.seconds ?? loaded.preview.plan.duration) || null };
}

/** What made a project that was opened from disk, so "Otra versión" can make it again; null when its photo folder is not clear. */
function requestFor(project: Project, home: string | null): NewProjectRequest | null {
  const film = project.films[0];
  const folder = mediaFolderOf((film?.tracks.visual ?? []).filter((c) => c.kind === 'photo' || c.kind === 'video').map((c) => c.source), home);
  const songs = film?.tracks.audio.filter((a) => a.kind === 'music').flatMap((a) => a.songs.map((s) => s.file)) ?? [];
  if (!film || !folder || songs.length === 0 || project.films.length > 1) {
    return null;
  }
  return { mediaFolder: folder, songs: [...new Set(songs)], style: project.style as NewProjectRequest['style'], seed: project.seed, timing: film.timing, theme: film.theme ?? null, name: project.name === introTitle(film.intro) ? undefined : project.name };
}

function preparePreview(project: Project, onProgress: Parameters<typeof rpc>[2]): { promise: Promise<PreviewReply>; cancel: () => void } {
  return rpc<PreviewReply>('preview.prepare', { project, width: 960, deferAudio: true }, onProgress);
}

export function App(): React.JSX.Element {
  const { t } = useT();
  const { theme, toggle } = useTheme();
  const [screen, setScreen] = useState<Screen>({ name: 'check' });
  const [recent, setRecent] = useState<RecentProject[]>([]);
  const [exportOpen, setExportOpen] = useState(false);
  /** The film this one was made from with «Otra versión»: Ajustes offers the way back. */
  const [previous, setPrevious] = useState<{ path: string; name: string } | null>(null);
  const home = useRef<string | null>(null);

  const refreshRecent = useCallback(() => {
    void window.muninn.recent.list().then(setRecent);
  }, []);
  useEffect(refreshRecent, [refreshRecent]);
  useEffect(() => {
    // the server forgets the transition preferences when it restarts: send them at start-up, after a crash and after a restart on purpose
    syncTransitionPrefs();
    return window.muninn.onEvent((e) => {
      if (e.method === 'engine.stopped' || e.method === 'engine.restarted') {
        syncTransitionPrefs();
      }
    });
  }, []);
  // the library looks for new photos in the folders it watches, quietly, once per start (nothing happens when it watches none)
  useEffect(() => {
    void rpc('library.scan', {}).promise.catch(() => undefined);
  }, []);
  useEffect(() => {
    void window.muninn.appInfo().then((info) => {
      home.current = info.home;
    });
  }, []);

  // Closing the window: the editor saves what is pending first, and work in progress is reported so the main process can ask.
  // A save that takes a while says so on screen until it ends, or until the person chooses to stay (R4-2).
  const [closingShown, setClosingShown] = useState(false);
  useEffect(() => {
    const notice = new ClosingNotice(setClosingShown);
    const offRequest = window.muninn.onCloseRequest(() =>
      notice.during(async () => {
        const saved = await flushEditor();
        return { unsaved: !saved, busy: busyLabel() };
      }),
    );
    const offKept = window.muninn.onCloseKept(() => notice.hide());
    return () => {
      offRequest();
      offKept();
      notice.hide();
    };
  }, []);

  // The engine stopped on its own (a crash): the next call starts it again, but what was running has been lost.
  useEffect(
    () =>
      window.muninn.onEvent((event) => {
        if (event.method === 'engine.stopped') {
          toast.error(t('misc.app.engineStopped'), { description: t('misc.app.engineRestarted') });
        }
      }),
    [],
  );

  const createJob = useCallback((request: NewProjectRequest): Job => ({
    id: crypto.randomUUID(),
    title: t('misc.app.creatingFilm'),
    mosaicFolder: request.mediaFolder,
    run: (onProgress) => {
      let current: { cancel: () => void } = { cancel: () => undefined };
      const promise = (async (): Promise<Loaded> => {
        // what only the app uses stays here
        const { fillMusic, libraryIds, ...server } = request;
        const created = rpc<ProjectReply>('project.new', server, onProgress);
        current = created;
        const reply = (await created.promise) as ProjectReply & { skipped?: Loaded['skipped'] };
        const { skipped } = reply;
        let project = reply.project;
        if (fillMusic) {
          // «Alargar la película hasta que acabe la música»: every song back to its end and the film fitted to them
          const songs = await fullPlaylist(project, request.songs, libraryIds).catch(() => null);
          if (songs) {
            const filled = rpc<EditReply>('project.update', { project: arrangeSongs(project, () => songs, true), includePlan: false, ...NEW_MUSIC_FITTED.options });
            current = filled;
            project = (await filled.promise).project;
          }
        }
        const prep = preparePreview(project, onProgress);
        current = prep;
        return { project, preview: await prep.promise, path: null, request, skipped };
      })();
      return { promise, cancel: () => current.cancel() };
    },
  }), []);

  /** «Empezar desde cero»: an empty film (or the folder's photos in date order) that the person puts together in the editor. */
  const blankJob = useCallback((request: BlankProjectRequest): Job => ({
    id: crypto.randomUUID(),
    title: t('misc.app.creatingFilm'),
    mosaicFolder: request.mediaFolder,
    run: (onProgress) => {
      let current: { cancel: () => void } = { cancel: () => undefined };
      const promise = (async (): Promise<Loaded> => {
        const created = rpc<ProjectReply>('project.blank', request, onProgress);
        current = created;
        const reply = (await created.promise) as ProjectReply & { skipped?: Loaded['skipped'] };
        const prep = preparePreview(reply.project, onProgress);
        current = prep;
        return { project: reply.project, preview: await prep.promise, path: null, request: null, skipped: reply.skipped };
      })();
      return { promise, cancel: () => current.cancel() };
    },
  }), []);

  const openJob = useCallback((path: string): Job => ({
    id: crypto.randomUUID(),
    path,
    title: t('misc.app.openingProject'),
    mosaicFolder: null,
    run: (onProgress) => {
      let current: { cancel: () => void } = { cancel: () => undefined };
      const promise = (async (): Promise<Loaded> => {
        const opened = rpc<ProjectReply>('project.open', { path });
        current = opened;
        const reply = await opened.promise;
        const { project } = reply;
        const prep = preparePreview(viewOf(project, project.films[0]?.id ?? ''), onProgress);
        current = prep;
        const lengths = project.films.length > 1 ? sectionLengths(project).catch(() => null) : null;
        return { project, preview: await prep.promise, path, seconds: (await lengths) ? [...(await lengths)!.values()].reduce((sum, s) => sum + s, 0) : null, request: requestFor(project, home.current), missing: reply.missing, mediaTotal: reply.mediaTotal, lastPlaces: reply.lastPlaces, notice: reply.notice, recoveredFrom: reply.recoveredFrom, package: reply.package ?? null, history: reply.history ?? null };
      })();
      return { promise, cancel: () => current.cancel() };
    },
  }), []);

  const sectionJob = useCallback((into: SectionFor, source: SectionSource): Job => ({
    id: crypto.randomUUID(),
    title: t('sections.new.creating'),
    mosaicFolder: 'film' in source ? source.film.mediaFolder : 'blank' in source ? source.blank.mediaFolder : null,
    run: (onProgress) => makeSection(into.path, source, onProgress),
  }), []);

  /** Leaves the editor (if it is open) only once its last edits are on disk; when they cannot be saved, asks first. Asked again meanwhile, only the last one goes on. */
  const [leaveEditor] = useState(() => lastWins(async (): Promise<boolean> => {
    // a film being put together on new songs can take long: the way out is to stay, and the save goes on (as when closing the window)
    let stay = (): void => undefined;
    const stayed = new Promise<'stay'>((resolve) => (stay = () => resolve('stay')));
    const saved = await runWorking({ title: t('misc.app.savingFilm'), onCancel: () => stay() }, () => Promise.race([flushEditor(), stayed]));
    if (saved === 'stay') {
      return false;
    }
    if (saved) {
      return true;
    }
    return new Promise<boolean>((resolve) => {
      toast.error(t('misc.app.unsavedTitle'), {
        description: t('misc.app.unsavedBody'),
        duration: 10000,
        action: { label: t('misc.app.leaveWithoutSaving'), onClick: () => resolve(true) },
        onDismiss: () => resolve(false),
        onAutoClose: () => resolve(false),
      });
    });
  }));

  // The work the loading screen is for. A film asked for while another one loads replaces it at once, but its screen is still there for a moment: what the
  // first one brings by then must not take the place of the second (FE-06).
  const loadingJob = useRef<Job | null>(null);
  /** True when this work is still the one wanted; it is over then. */
  const finishJob = (job: Job): boolean => {
    if (loadingJob.current !== job) {
      return false;
    }
    loadingJob.current = null;
    return true;
  };

  const startCreate = useCallback((request: NewProjectRequest) => {
    void leaveEditor().then((ok) => {
      if (ok) {
        const job = createJob(request);
        loadingJob.current = job;
        setScreen((s) => ({ name: 'loading', job, back: s.name === 'editor' ? editorPath.current : null, fromName: s.name === 'editor' ? s.loaded.project.name || t('misc.app.defaultFilmName') : '', request }));
      }
    });
  }, [createJob, leaveEditor]);

  const startBlank = useCallback((request: BlankProjectRequest) => {
    void leaveEditor().then((ok) => {
      if (ok) {
        const job = blankJob(request);
        loadingJob.current = job;
        setScreen({ name: 'loading', job, back: null, fromName: '' });
      }
    });
  }, [blankJob, leaveEditor]);

  const startSection = useCallback((into: SectionFor, source: SectionSource) => {
    const job = sectionJob(into, source);
    loadingJob.current = job;
    setScreen({ name: 'loading', job, back: null, fromName: '', request: 'film' in source ? source.film : undefined, into });
  }, [sectionJob]);

  const editorPath = useRef<string | null>(null);
  const editorLoaded = useRef<Loaded | null>(null);
  const onSaved = useCallback(
    (path: string, name: string) => {
      editorPath.current = path;
      void window.muninn.recent.add({ path, name: name || baseName(path), ...recentCard(editorLoaded.current) }).then(refreshRecent);
    },
    [refreshRecent],
  );

  const open = useCallback((path: string) => {
    void leaveEditor().then((ok) => {
      if (!ok) {
        return;
      }
      editorPath.current = path;
      // The same project asked for again while it is opening (a repeated Ctrl+O) goes on loading; another one replaces it.
      if (loadingJob.current?.path === path) {
        return;
      }
      const job = openJob(path);
      loadingJob.current = job;
      setScreen({ name: 'loading', job, back: null, fromName: '' });
    });
  }, [openJob, leaveEditor]);

  /** «+ Sección»: the film goes to its file first; the new part is chosen on the start screen, like a new film. */
  const chooseSection = useCallback((name: string) => {
    void leaveEditor().then((ok) => {
      const path = editorPath.current;
      if (ok && path) {
        setExportOpen(false);
        setScreen({ name: 'start', into: { path, name } });
      }
    });
  }, [leaveEditor]);

  const goHome = useCallback(() => {
    void leaveEditor().then((ok) => {
      if (ok) {
        setExportOpen(false);
        setScreen({ name: 'start' });
      }
    });
  }, [leaveEditor]);

  // A `.muninn` double-clicked in the file manager (before Muninn started, or while it is open) opens once the check screen is passed.
  const [asked, setAsked] = useState<string | null>(null);
  useEffect(() => window.muninn.onOpenProject(setAsked), []);
  useEffect(() => {
    if (asked && screen.name !== 'check') {
      setAsked(null);
      open(asked);
    }
  }, [asked, screen.name, open]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'o') {
        e.preventDefault();
        // Not over a dialog: an export or a disc in progress must not lose its window.
        if (document.querySelector('[role=dialog], [role=alertdialog]') || busyLabel()) {
          return;
        }
        void window.muninn.pickProject().then((p) => p && open(p));
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open]);

  const body = ((): React.JSX.Element => {
    switch (screen.name) {
      case 'check':
        return <Check onContinue={() => setScreen({ name: 'start' })} />;
      case 'library':
        return (
          <Library
            theme={theme}
            toggleTheme={toggle}
            onBack={() => setScreen({ name: 'start' })}
            onImport={() => setScreen({ name: 'import', from: 'library' })}
            onNewFilm={(folder, count, theme) => {
              toast(t('misc.app.filesReady', { count }), { description: t('misc.app.filesReadyHint') });
              setScreen({ name: 'start', prefill: folder, prefillTheme: theme ?? null });
            }}
          />
        );
      case 'import':
        return (
          <Import
            theme={theme}
            toggleTheme={toggle}
            onBack={() => setScreen(screen.from === 'library' ? { name: 'library' } : { name: 'start' })}
            onOpenLibrary={() => setScreen({ name: 'library' })}
            onNewFilm={(folder) => setScreen({ name: 'start', prefill: folder })}
          />
        );
      case 'start': {
        const { into } = screen;
        return (
          <Start
            key={`${into?.path ?? ''}:${screen.prefill ?? 'start'}`}
            prefillFolder={screen.prefill ?? null}
            prefillSongs={screen.prefillSongs}
            prefillTheme={screen.prefillTheme ?? null}
            onLibrary={() => setScreen({ name: 'library' })}
            onImport={() => setScreen({ name: 'import', from: 'start' })}
            theme={theme}
            toggleTheme={toggle}
            recent={recent}
            onCreate={into ? (film) => startSection(into, { film }) : startCreate}
            onCreateBlank={into ? (blank) => startSection(into, { blank }) : startBlank}
            // the film itself, chosen by mistake, is just opened again
            onOpen={into ? (saved) => (saved === into.path ? open(saved) : startSection(into, { saved })) : open}
            section={into ? { name: into.name, onBack: () => open(into.path) } : null}
            onForgetRecent={(p) => void window.muninn.recent.remove(p).then(refreshRecent)}
          />
        );
      }
      case 'loading':
        return (
          <Loading
            key={screen.job.id}
            job={screen.job}
            onDone={(loaded) => {
              if (!finishJob(screen.job)) {
                return;
              }
              if (loaded.path) {
                void window.muninn.recent.add({ path: loaded.path, name: loaded.project.name || baseName(loaded.path), ...recentCard(loaded) }).then(refreshRecent);
              }
              editorPath.current = loaded.path;
              editorLoaded.current = loaded;
              if (screen.back) {
                const back = screen.back;
                const was = screen.fromName;
                // Versions are told apart by name: «Title · version 2» (a name written in either language is recognised).
                const number = /\u00b7 (?:versi\u00f3n|version) (\d+)$/.exec(was)?.[1];
                const base = was.replace(/ \u00b7 (?:versi\u00f3n|version) \d+$/, '');
                const named = { ...loaded, project: { ...loaded.project, name: t('misc.app.versionName', { name: base, number: Number(number ?? 1) + 1 }) } };
                setPrevious({ path: back, name: was });
                setScreen({ name: 'editor', loaded: named });
                toast(t('misc.app.anotherVersion'), { action: { label: t('misc.app.backToPrevious'), onClick: () => open(back) } });
              } else {
                setPrevious(null);
                setScreen({ name: 'editor', loaded });
              }
            }}
            // cancelling the analysis goes back to the start screen with the same folder and songs (RB-25)
            onCancel={() => {
              if (!finishJob(screen.job)) {
                return;
              }
              if (screen.back) {
                open(screen.back);
              } else {
                setScreen({ name: 'start', prefill: screen.request?.mediaFolder ?? null, prefillSongs: screen.request?.songs, into: screen.into });
              }
            }}
            onError={(e) => {
              if (finishJob(screen.job)) {
                if (screen.into) {
                  // the film is as it was: only the new section could not be made
                  toast.error(t('sections.new.failed'), { description: friendlyError(e), duration: 12000 });
                  setScreen({ name: 'start', prefill: screen.request?.mediaFolder ?? null, prefillSongs: screen.request?.songs, into: screen.into });
                  return;
                }
                setScreen({ name: 'error', message: friendlyError(e), details: errorDetails(e) });
              }
            }}
          />
        );
      case 'editor': {
        const { loaded } = screen;
        return (
          <Editor
            loaded={loaded}
            theme={theme}
            toggleTheme={toggle}
            onHome={goHome}
            onSaved={onSaved}
            canVary={loaded.request !== null}
            previousVersion={previous ? { name: previous.name, onOpen: () => open(previous.path) } : null}
            onVary={() => loaded.request && startCreate({ ...loaded.request, seed: Math.floor(Math.random() * 1_000_000) })}
            openExport={exportOpen}
            onExportOpenChange={setExportOpen}
            onOpenProject={open}
            onAddSection={chooseSection}
            onReopen={() => {
              const path = editorPath.current;
              if (path) {
                open(path);
              } else {
                goHome();
              }
            }}
          />
        );
      }
      case 'error':
        return (
          <div className="screen-in grid h-full place-items-center px-12">
            <div className="max-w-[560px] space-y-5 text-center">
              <h1 className="font-display text-3xl font-semibold tracking-tight">{t('misc.app.failedTitle')}</h1>
              <p className="text-muted-foreground select-text">{screen.message}</p>
              {screen.details ? (
                <details className="mx-auto max-w-full text-left text-sm text-muted-foreground">
                  <summary className="mx-auto w-fit cursor-pointer rounded-md px-2 py-1 hover:text-foreground focus-visible:outline-2 focus-visible:outline-accent">{t('misc.app.viewDetails')}</summary>
                  <p className="mt-2 max-h-40 overflow-y-auto break-words rounded-lg bg-raised p-3 font-mono text-xs select-text">{screen.details}</p>
                </details>
              ) : null}
              <Button variant="primary" onClick={() => setScreen({ name: 'start' })}>
                {t('misc.app.backToStart')}
              </Button>
            </div>
          </div>
        );
    }
  })();

  const reopen = screen.name === 'editor' && editorPath.current ? editorPath.current : null;
  return (
    <TooltipProvider>
      <JobsProvider>
      <ErrorBoundary
        resetKey={screen.name === 'loading' ? screen.job.id : screen.name === 'editor' ? `editor:${screen.loaded.path ?? ''}:${String(screen.loaded.project.seed)}` : screen.name}
        onHome={() => {
          setExportOpen(false);
          setScreen({ name: 'start' });
        }}
        onReopen={reopen ? () => open(reopen) : null}
      >
        {body}
      </ErrorBoundary>
      <QueuePanel />
      <CleanDialog />
      <AppSettings />
      </JobsProvider>
      <WorkingOverlay />
      <Toaster theme={theme} />
      {closingShown ? <ClosingCard /> : null}
    </TooltipProvider>
  );
}
