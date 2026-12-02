import { introTitle } from './lib/edit';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Toaster } from '@/components/ui/sonner';
import { TooltipProvider } from '@/components/ui/tooltip';
import { baseName } from '@/lib/format';
import { errorDetails, friendlyError } from '@/lib/errors';
import { rpc } from '@/lib/rpc';
import { useTheme } from '@/lib/theme';
import type { Loaded, NewProjectRequest, PreviewReply, Project, ProjectReply } from '@/lib/types';
import { Check } from '@/screens/Check';
import { Editor } from '@/screens/Editor';
import { Import } from '@/screens/Import';
import { Library } from '@/screens/Library';
import { Loading, type Job } from '@/screens/Loading';
import { Start } from '@/screens/Start';
import type { RecentProject } from '@shared/api';

type Screen = { name: 'check' } | { name: 'start'; prefill?: string | null } | { name: 'library' } | { name: 'import'; from: 'start' | 'library' } | { name: 'loading'; job: Job; back: string | null; fromName: string } | { name: 'editor'; loaded: Loaded } | { name: 'error'; message: string; details: string };

/** What the «Recientes» poster needs: the first picture that has a thumbnail, and how long the film is. */
function recentCard(loaded: Loaded | null): { cover: string | null; seconds: number | null } {
  if (!loaded) {
    return { cover: null, seconds: null };
  }
  const clips = loaded.project.films[0]?.tracks.visual ?? [];
  const first = clips.find((c) => loaded.preview.thumbnails[c.id]);
  return { cover: first ? (loaded.preview.thumbnails[first.id] ?? null) : null, seconds: loaded.preview.plan.duration > 0 ? Math.round(loaded.preview.plan.duration) : null };
}

/** Original media folder of a project that was opened from disk (the folder all its clips share). */
function commonFolder(project: Project): string | null {
  const dirs = (project.films[0]?.tracks.visual ?? []).map((c) => c.source.split('/').slice(0, -1));
  if (dirs.length === 0) {
    return null;
  }
  let common = dirs[0] ?? [];
  for (const d of dirs) {
    let i = 0;
    while (i < common.length && i < d.length && common[i] === d[i]) {
      i++;
    }
    common = common.slice(0, i);
  }
  return common.join('/') || '/';
}

function requestFor(project: Project): NewProjectRequest | null {
  const film = project.films[0];
  const folder = commonFolder(project);
  const songs = film?.tracks.audio.filter((a) => a.kind === 'music').flatMap((a) => a.songs.map((s) => s.file)) ?? [];
  if (!film || !folder || songs.length === 0) {
    return null;
  }
  return { mediaFolder: folder, songs: [...new Set(songs)], style: project.style as NewProjectRequest['style'], seed: project.seed, timing: film.timing, theme: film.theme ?? null, name: project.name === introTitle(film.intro) ? undefined : project.name };
}

function preparePreview(project: Project, onProgress: Parameters<typeof rpc>[2]): { promise: Promise<PreviewReply>; cancel: () => void } {
  return rpc<PreviewReply>('preview.prepare', { project, width: 960, deferAudio: true }, onProgress);
}

export function App(): React.JSX.Element {
  const { theme, toggle } = useTheme();
  const [screen, setScreen] = useState<Screen>({ name: 'check' });
  const [recent, setRecent] = useState<RecentProject[]>([]);
  const [exportOpen, setExportOpen] = useState(false);
  /** The film this one was made from with «Otra versión»: Ajustes offers the way back. */
  const [previous, setPrevious] = useState<{ path: string; name: string } | null>(null);

  const refreshRecent = useCallback(() => {
    void window.muninn.recent.list().then(setRecent);
  }, []);
  useEffect(refreshRecent, [refreshRecent]);
  // the library looks for new photos in the folders it watches, quietly, once per start (nothing happens when it watches none)
  useEffect(() => {
    void rpc('library.scan', {}).promise.catch(() => undefined);
  }, []);

  const createJob = useCallback((request: NewProjectRequest): Job => ({
    title: 'Creando tu película',
    mosaicFolder: request.mediaFolder,
    run: (onProgress) => {
      let current: { cancel: () => void } = { cancel: () => undefined };
      const promise = (async (): Promise<Loaded> => {
        const created = rpc<ProjectReply>('project.new', request, onProgress);
        current = created;
        const { project, skipped } = (await created.promise) as ProjectReply & { skipped?: Loaded['skipped'] };
        const prep = preparePreview(project, onProgress);
        current = prep;
        return { project, preview: await prep.promise, path: null, request, skipped };
      })();
      return { promise, cancel: () => current.cancel() };
    },
  }), []);

  const openJob = useCallback((path: string): Job => ({
    title: 'Abriendo tu proyecto',
    mosaicFolder: null,
    run: (onProgress) => {
      let current: { cancel: () => void } = { cancel: () => undefined };
      const promise = (async (): Promise<Loaded> => {
        const opened = rpc<ProjectReply>('project.open', { path });
        current = opened;
        const { project } = await opened.promise;
        const prep = preparePreview(project, onProgress);
        current = prep;
        return { project, preview: await prep.promise, path, request: requestFor(project) };
      })();
      return { promise, cancel: () => current.cancel() };
    },
  }), []);

  const startCreate = useCallback((request: NewProjectRequest) => {
    setScreen((s) => ({ name: 'loading', job: createJob(request), back: s.name === 'editor' ? editorPath.current : null, fromName: s.name === 'editor' ? s.loaded.project.name || 'Mi película' : '' }));
  }, [createJob]);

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
    editorPath.current = path;
    setScreen({ name: 'loading', job: openJob(path), back: null, fromName: '' });
  }, [openJob]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'o') {
        e.preventDefault();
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
            onNewFilm={(folder, count) => {
              toast(`${count} ${count === 1 ? 'archivo preparado' : 'archivos preparados'}`, { description: 'Añade la música y crea la película.' });
              setScreen({ name: 'start', prefill: folder });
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
      case 'start':
        return (
          <Start
            key={screen.prefill ?? 'start'}
            prefillFolder={screen.prefill ?? null}
            onLibrary={() => setScreen({ name: 'library' })}
            onImport={() => setScreen({ name: 'import', from: 'start' })}
            theme={theme}
            toggleTheme={toggle}
            recent={recent}
            onCreate={startCreate}
            onOpen={open}
            onForgetRecent={(p) => void window.muninn.recent.remove(p).then(refreshRecent)}
          />
        );
      case 'loading':
        return (
          <Loading
            key={screen.job.title + String(screen.back === null)}
            job={screen.job}
            onDone={(loaded) => {
              if (loaded.path) {
                void window.muninn.recent.add({ path: loaded.path, name: loaded.project.name || baseName(loaded.path), ...recentCard(loaded) }).then(refreshRecent);
              }
              editorPath.current = loaded.path;
              editorLoaded.current = loaded;
              if (loaded.skipped && loaded.skipped.length > 0) {
                const list = loaded.skipped;
                toast(`No se pudieron usar ${list.length === 1 ? '1 archivo' : `${list.length} archivos`}`, {
                  duration: 20000,
                  description: (
                    <ul className="mt-1 max-h-32 space-y-1 overflow-y-auto break-words select-text text-xs">
                      {list.map((s) => (
                        <li key={s.file}>
                          <span className="font-medium">{baseName(s.file)}</span>: {s.message}
                        </li>
                      ))}
                    </ul>
                  ),
                });
              }

              if (screen.back) {
                const back = screen.back;
                const was = screen.fromName;
                // Versions are told apart by name: «Título · versión 2».
                const number = /\u00b7 versi\u00f3n (\d+)$/.exec(was)?.[1];
                const base = was.replace(/ \u00b7 versi\u00f3n \d+$/, '');
                const named = { ...loaded, project: { ...loaded.project, name: `${base} \u00b7 versi\u00f3n ${Number(number ?? 1) + 1}` } };
                setPrevious({ path: back, name: was });
                setScreen({ name: 'editor', loaded: named });
                toast('Aquí tienes otra versión', { action: { label: 'Volver a la anterior', onClick: () => open(back) } });
              } else {
                setPrevious(null);
                setScreen({ name: 'editor', loaded });
              }
            }}
            onCancel={() => (screen.back ? open(screen.back) : setScreen({ name: 'start' }))}
            onError={(e) => setScreen({ name: 'error', message: friendlyError(e), details: errorDetails(e) })}
          />
        );
      case 'editor': {
        const { loaded } = screen;
        return (
          <Editor
            loaded={loaded}
            theme={theme}
            toggleTheme={toggle}
            onHome={() => {
              setExportOpen(false);
              setScreen({ name: 'start' });
            }}
            onSaved={onSaved}
            canVary={loaded.request !== null}
            previousVersion={previous ? { name: previous.name, onOpen: () => open(previous.path) } : null}
            onVary={() => loaded.request && startCreate({ ...loaded.request, seed: Math.floor(Math.random() * 1_000_000) })}
            openExport={exportOpen}
            onExportOpenChange={setExportOpen}
          />
        );
      }
      case 'error':
        return (
          <div className="screen-in grid h-full place-items-center px-12">
            <div className="max-w-[560px] space-y-5 text-center">
              <h1 className="font-display text-3xl font-semibold tracking-tight">No ha podido ser</h1>
              <p className="text-muted-foreground select-text">{screen.message}</p>
              {screen.details ? (
                <details className="mx-auto max-w-full text-left text-sm text-muted-foreground">
                  <summary className="mx-auto w-fit cursor-pointer rounded-md px-2 py-1 hover:text-foreground focus-visible:outline-2 focus-visible:outline-accent">Ver detalles</summary>
                  <p className="mt-2 max-h-40 overflow-y-auto break-words rounded-lg bg-raised p-3 font-mono text-xs select-text">{screen.details}</p>
                </details>
              ) : null}
              <Button variant="primary" onClick={() => setScreen({ name: 'start' })}>
                Volver al inicio
              </Button>
            </div>
          </div>
        );
    }
  })();

  return (
    <TooltipProvider>
      {body}
      <Toaster theme={theme} />
    </TooltipProvider>
  );
}
