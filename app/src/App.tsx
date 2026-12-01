import * as React from 'react';
import { useCallback, useEffect, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Toaster } from '@/components/ui/sonner';
import { TooltipProvider } from '@/components/ui/tooltip';
import { baseName } from '@/lib/format';
import { rpc } from '@/lib/rpc';
import { useTheme } from '@/lib/theme';
import type { Loaded, NewProjectRequest, PreviewReply, Project, ProjectReply } from '@/lib/types';
import { Editor } from '@/screens/Editor';
import { Loading, type Job } from '@/screens/Loading';
import { Start } from '@/screens/Start';
import type { RecentProject } from '@shared/api';

type Screen = { name: 'start' } | { name: 'loading'; job: Job; back: Loaded | null } | { name: 'editor'; loaded: Loaded } | { name: 'error'; message: string };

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
  return { mediaFolder: folder, songs: [...new Set(songs)], style: project.style as NewProjectRequest['style'], seed: project.seed, timing: film.timing, name: project.name };
}

function preparePreview(project: Project, onProgress: Parameters<typeof rpc>[2]): { promise: Promise<PreviewReply>; cancel: () => void } {
  return rpc<PreviewReply>('preview.prepare', { project, width: 960 }, onProgress);
}

export function App(): React.JSX.Element {
  const { theme, toggle } = useTheme();
  const [screen, setScreen] = useState<Screen>({ name: 'start' });
  const [recent, setRecent] = useState<RecentProject[]>([]);
  const [exportOpen, setExportOpen] = useState(false);

  const refreshRecent = useCallback(() => {
    void window.muninn.recent.list().then(setRecent);
  }, []);
  useEffect(refreshRecent, [refreshRecent]);

  const createJob = useCallback((request: NewProjectRequest): Job => ({
    title: 'Creando tu película',
    mosaicFolder: request.mediaFolder,
    run: (onProgress) => {
      let current: { cancel: () => void } = { cancel: () => undefined };
      const promise = (async (): Promise<Loaded> => {
        const created = rpc<ProjectReply>('project.new', request, onProgress);
        current = created;
        const { project } = await created.promise;
        const prep = preparePreview(project, onProgress);
        current = prep;
        return { project, preview: await prep.promise, path: null, request };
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
    setScreen((s) => ({ name: 'loading', job: createJob(request), back: s.name === 'editor' ? s.loaded : null }));
  }, [createJob]);

  const save = useCallback(async (loaded: Loaded): Promise<void> => {
    let path = loaded.path;
    if (!path) {
      path = await window.muninn.pickProjectSavePath(loaded.project.name || 'Mi película');
      if (!path) {
        return;
      }
    }
    try {
      await rpc('project.save', { path, project: loaded.project }).promise;
      await window.muninn.recent.add({ path, name: loaded.project.name || baseName(path) });
      refreshRecent();
      setScreen((s) => (s.name === 'editor' ? { name: 'editor', loaded: { ...s.loaded, path } } : s));
      toast.success('Proyecto guardado');
    } catch (e) {
      toast.error('No se ha podido guardar el proyecto', { description: e instanceof Error ? e.message : undefined });
    }
  }, [refreshRecent]);

  const open = useCallback((path: string) => {
    setScreen({ name: 'loading', job: openJob(path), back: null });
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
      case 'start':
        return (
          <Start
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
                void window.muninn.recent.add({ path: loaded.path, name: loaded.project.name || baseName(loaded.path) }).then(refreshRecent);
              }
              setScreen({ name: 'editor', loaded });
              if (screen.back) {
                const previous = screen.back;
                toast('Aquí tienes otra versión', { action: { label: 'Deshacer', onClick: () => setScreen({ name: 'editor', loaded: previous }) } });
              }
            }}
            onCancel={() => setScreen(screen.back ? { name: 'editor', loaded: screen.back } : { name: 'start' })}
            onError={(message) => setScreen({ name: 'error', message })}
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
            onSave={() => void save(loaded)}
            canVary={loaded.request !== null}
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
