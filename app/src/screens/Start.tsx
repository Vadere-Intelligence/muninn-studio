import { ArrowRight, Camera, FolderOpen, GripVertical, Images, Library, Music2, Plus, SlidersHorizontal, X } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Brand } from '@/components/Brand';
import { DEFAULT_SETTINGS, SettingsPanel, type Settings } from '@/components/SettingsPanel';
import { ThemePicker } from '@/components/ThemePicker';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Tip } from '@/components/ui/tooltip';
import { baseName, clock, plural, songTitle } from '@/lib/format';
import { listFolder, runPool, spread, thumbnail, type FolderListing } from '@/lib/media';
import { fileUrl, rpc } from '@/lib/rpc';
import type { Theme } from '@/lib/theme';
import { useThemes } from '@/lib/themes';
import type { NewProjectRequest, SongInfo } from '@/lib/types';
import { cn } from '@/lib/utils';
import type { RecentProject } from '@shared/api';

interface Props {
  theme: Theme;
  toggleTheme: () => void;
  recent: RecentProject[];
  onCreate: (request: NewProjectRequest) => void;
  onOpen: (path: string) => void;
  onForgetRecent: (path: string) => void;
  /** A folder chosen elsewhere (the library's «Nueva película»): it starts as if it had been dropped here. */
  prefillFolder?: string | null;
  onLibrary: () => void;
  onImport: () => void;
}

type DropTarget = 'folder' | 'songs' | null;

function useMosaic(folder: string | null): { listing: FolderListing | null; thumbs: string[] } {
  const [listing, setListing] = useState<FolderListing | null>(null);
  const [thumbs, setThumbs] = useState<string[]>([]);
  useEffect(() => {
    setListing(null);
    setThumbs([]);
    if (!folder) {
      return;
    }
    let cancelled = false;
    void listFolder(folder)
      .then(async (l) => {
        if (cancelled) {
          return;
        }
        setListing(l);
        const picks = spread([...l.photos, ...l.videos.slice(0, 2)], 9);
        const out: string[] = [];
        await runPool(
          picks,
          3,
          async (p, i) => {
            const t = await thumbnail(p, 480);
            if (!cancelled) {
              out[i] = t;
              setThumbs(out.filter(Boolean));
            }
          },
          () => cancelled,
        );
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [folder]);
  return { listing, thumbs };
}

export function Start({ theme, toggleTheme, recent, onCreate, onOpen, onForgetRecent, prefillFolder = null, onLibrary, onImport }: Props): React.JSX.Element {
  const [folder, setFolder] = useState<string | null>(prefillFolder);
  const [songs, setSongs] = useState<string[]>([]);
  const [settings, setSettings] = useState<Settings>(DEFAULT_SETTINGS);
  const themes = useThemes();
  const [dropTarget, setDropTarget] = useState<DropTarget>(null);
  const [dragFrom, setDragFrom] = useState<number | null>(null);
  const [dragOver, setDragOver] = useState<number | null>(null);
  const dragDepth = useRef(0);
  const { listing, thumbs } = useMosaic(folder);
  const [info, setInfo] = useState<Record<string, SongInfo>>({});
  useEffect(() => {
    const missingFiles = songs.filter((s) => !info[s]);
    if (missingFiles.length === 0) {
      return;
    }
    let alive = true;
    rpc<{ songs: SongInfo[] }>('media.songs', { files: missingFiles })
      .promise.then((r) => alive && setInfo((prev) => ({ ...prev, ...Object.fromEntries(r.songs.map((x) => [x.file, x])) })))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [songs, info]);
  const musicSeconds = songs.reduce((sum, s) => sum + (info[s]?.duration ?? 0), 0);

  const addSongs = useCallback((paths: string[]) => {
    setSongs((prev) => [...prev, ...paths.filter((p) => !prev.includes(p))]);
  }, []);

  const chooseFolder = useCallback(async () => {
    const p = await window.muninn.pickFolder();
    if (p) {
      setFolder(p);
    }
  }, []);
  const chooseSongs = useCallback(async () => {
    addSongs(await window.muninn.pickSongs());
  }, [addSongs]);

  const handleDrop = useCallback(
    async (event: React.DragEvent) => {
      event.preventDefault();
      dragDepth.current = 0;
      setDropTarget(null);
      if (event.dataTransfer.types.includes('application/x-muninn-song')) {
        return;
      }
      const paths = Array.from(event.dataTransfer.files).map((f) => window.muninn.pathForFile(f));
      const kinds = await window.muninn.classify(paths);
      const folderDrop = kinds.find((k) => k.kind === 'folder');
      const projectDrop = kinds.find((k) => k.kind === 'project');
      const audio = kinds.filter((k) => k.kind === 'audio').map((k) => k.path);
      if (audio.length > 0) {
        addSongs(audio);
      }
      if (folderDrop) {
        setFolder(folderDrop.path);
      } else if (projectDrop && audio.length === 0) {
        onOpen(projectDrop.path);
      }
    },
    [addSongs, onOpen],
  );

  const onDragOver = (event: React.DragEvent): void => {
    if (event.dataTransfer.types.includes('application/x-muninn-song')) {
      return;
    }
    event.preventDefault();
    const item = event.dataTransfer.items[0];
    setDropTarget(item && item.type.startsWith('audio/') ? 'songs' : 'folder');
  };

  const moveSong = (from: number, to: number): void => {
    setSongs((prev) => {
      if (from === to || to < 0 || to >= prev.length) {
        return prev;
      }
      const next = [...prev];
      const [item] = next.splice(from, 1);
      next.splice(to, 0, item as string);
      return next;
    });
  };

  const ready = folder !== null && songs.length > 0;
  const missing = folder === null ? 'Elige primero la carpeta de fotos.' : songs.length === 0 ? 'Añade al menos una canción.' : '';

  const create = (): void => {
    if (!folder) {
      return;
    }
    const theme = themes.find((t) => t.id === settings.theme) ?? null;
    onCreate({
      mediaFolder: folder,
      songs,
      style: theme?.style ?? settings.style,
      theme: theme?.id ?? null,
      seed: settings.seed,
      timing: { photoSeconds: settings.photoSeconds, transitionSeconds: settings.transitionSeconds, snapToBeat: true },
      intro: settings.intro ? 'auto' : 'off',
    });
  };

  return (
    <div
      className="screen-in relative flex h-full flex-col px-12 pb-8 pt-5"
      onDragEnter={() => {
        dragDepth.current++;
      }}
      onDragLeave={() => {
        dragDepth.current--;
        if (dragDepth.current <= 0) {
          setDropTarget(null);
        }
      }}
      onDragOver={onDragOver}
      onDrop={(e) => void handleDrop(e)}
    >
      <header className="mx-auto flex h-12 w-full max-w-[1500px] items-center justify-between">
        <Brand />
        <div className="flex items-center gap-2">
          <Tip label="Tus fotos y vídeos, con búsqueda, personas y álbumes">
            <Button variant="outline" onClick={onLibrary}>
              <Library /> Biblioteca
            </Button>
          </Tip>
          <Tip label="Traer fotos de la cámara, el móvil o una tarjeta">
            <Button variant="outline" onClick={onImport}>
              <Camera /> Importar
            </Button>
          </Tip>
          <Tip label="Abrir un proyecto guardado" shortcut="Ctrl+O">
            <Button variant="outline" onClick={() => void window.muninn.pickProject().then((p) => p && onOpen(p))}>
              <FolderOpen /> Abrir proyecto
            </Button>
          </Tip>
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      <div className="mx-auto flex min-h-0 w-full max-w-[1500px] flex-1 flex-col justify-center gap-6 pt-2">
        <div>
          <h1 className="font-display text-[clamp(32px,4.2vw,52px)] font-semibold leading-[1.05] tracking-tight">Tus fotos, hechas película.</h1>
          <p className="mt-2 text-base text-muted-foreground">Elige una carpeta, añade música y Muninn monta el resto.</p>
        </div>

        <div className="grid min-h-0 grid-cols-[minmax(0,1.55fr)_minmax(0,1fr)] gap-6">
          <FolderScreen folder={folder} listing={listing} thumbs={thumbs} active={dropTarget === 'folder'} onChoose={() => void chooseFolder()} />
          <section
            aria-label="Música"
            className={cn('flex min-h-0 flex-col rounded-xl border bg-surface p-5 transition-colors', dropTarget === 'songs' ? 'border-accent bg-accent/10' : 'border-border')}
          >
            <div className="mb-3 flex h-10 items-center justify-between">
              <h2 className="font-display text-xl font-semibold tracking-tight">Música</h2>
              {songs.length > 0 ? (
                <Button variant="ghost" onClick={() => void chooseSongs()}>
                  <Plus /> Añadir más
                </Button>
              ) : null}
            </div>
            {songs.length === 0 ? (
              <button
                type="button"
                onClick={() => void chooseSongs()}
                className="grid min-h-[168px] flex-1 place-items-center rounded-lg border border-dashed border-border text-center transition-colors hover:border-accent hover:bg-accent/5"
              >
                <span className="flex flex-col items-center gap-3 px-6">
                  <span className="grid size-12 place-items-center rounded-full bg-raised text-accent-text">
                    <Music2 className="size-5" />
                  </span>
                  <span className="font-medium">Arrastra tus canciones aquí</span>
                  <span className="text-sm text-muted-foreground">o pulsa para elegirlas. Sonarán en este orden.</span>
                </span>
              </button>
            ) : (
              <ul className="-mr-2 flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto pr-2" aria-label="Canciones, en orden de reproducción">
                {songs.map((s, i) => (
                  <li
                    key={s}
                    draggable
                    onDragStart={(e) => {
                      e.dataTransfer.setData('application/x-muninn-song', String(i));
                      e.dataTransfer.effectAllowed = 'move';
                      setDragFrom(i);
                    }}
                    onDragOver={(e) => {
                      if (dragFrom !== null) {
                        e.preventDefault();
                        setDragOver(i);
                      }
                    }}
                    onDrop={(e) => {
                      if (dragFrom !== null) {
                        e.preventDefault();
                        moveSong(dragFrom, i);
                      }
                      setDragFrom(null);
                      setDragOver(null);
                    }}
                    onDragEnd={() => {
                      setDragFrom(null);
                      setDragOver(null);
                    }}
                    className={cn(
                      'group flex h-14 shrink-0 items-center gap-3 rounded-lg bg-raised pl-2 pr-1 transition-[box-shadow,opacity]',
                      dragOver === i && dragFrom !== i && 'shadow-[0_-2px_0_0_var(--accent)]',
                      dragFrom === i && 'opacity-40',
                    )}
                  >
                    <GripVertical className="size-4 shrink-0 cursor-grab text-muted-foreground" aria-hidden="true" />
                    <span className="min-w-0 flex-1" title={baseName(s)}>
                      <span className="block truncate text-sm font-medium">{info[s]?.title ?? songTitle(s)}</span>
                      {info[s] ? (
                        <span className="block truncate text-xs text-muted-foreground">
                          {info[s]!.artist ? `${info[s]!.artist} · ` : ''}
                          {clock(info[s]!.duration)}
                        </span>
                      ) : null}
                    </span>
                    <Tip label="Quitar">
                      <Button variant="ghost" size="icon" className="size-9" onClick={() => setSongs((p) => p.filter((x) => x !== s))} aria-label={`Quitar ${songTitle(s)}`}>
                        <X />
                      </Button>
                    </Tip>
                  </li>
                ))}
              </ul>
            )}
            {songs.length > 0 ? (
              <p className="mt-3 text-xs text-muted-foreground">
                {musicSeconds > 0 ? `${plural(songs.length, 'canción', 'canciones')} · ${clock(musicSeconds)} de música. ` : ''}
                {songs.length > 1 ? 'Arrastra las canciones para cambiar el orden.' : ''}
              </p>
            ) : null}
          </section>
        </div>

        {themes.length > 0 ? (
          <section aria-label="Estilo de la película" className="min-w-0">
            <div className="mb-1 flex items-baseline gap-3">
              <h2 className="font-display text-lg font-semibold tracking-tight">Elige un estilo</h2>
              <span className="text-sm text-muted-foreground">{themes.find((t) => t.id === settings.theme)?.blurb ?? 'Opcional. Cambia el ritmo, los rótulos y los colores.'}</span>
            </div>
            <ThemePicker themes={themes} value={settings.theme} onChange={(id) => setSettings((s) => ({ ...s, theme: id }))} />
          </section>
        ) : null}

        <div className="flex items-center justify-between gap-4">
          <Popover>
            <Tip label="Estilo, tiempos y más">
              <PopoverTrigger asChild>
                <Button variant="outline">
                  <SlidersHorizontal /> Ajustes
                </Button>
              </PopoverTrigger>
            </Tip>
            <PopoverContent side="top">
              <SettingsPanel value={settings} onChange={setSettings} themeName={themes.find((t) => t.id === settings.theme)?.name ?? null} />
            </PopoverContent>
          </Popover>
          <div className="flex items-center gap-5">
            <p className="text-sm text-muted-foreground" aria-live="polite">
              {ready ? `${plural(songs.length, 'canción', 'canciones')} y ${listing ? plural(listing.photos.length + listing.videos.length, 'archivo', 'archivos') : 'tu carpeta'}.` : missing}
            </p>
            <Button variant="primary" size="lg" disabled={!ready} onClick={create}>
              Crear película <ArrowRight />
            </Button>
          </div>
        </div>
      </div>

      {recent.length > 0 ? (
        <nav aria-label="Proyectos recientes" className="mx-auto mt-4 flex w-full max-w-[1500px] items-center gap-3 overflow-hidden">
          <span className="shrink-0 text-sm text-muted-foreground">Recientes</span>
          <div className="flex min-w-0 gap-2 overflow-x-auto">
            {recent.slice(0, 5).map((r) => (
              <span key={r.path} className="group relative flex shrink-0">
                <button type="button" onClick={() => onOpen(r.path)} className="h-9 max-w-[220px] truncate rounded-lg bg-raised pl-3 pr-8 text-sm hover:bg-border" title={r.path}>
                  {r.name}
                </button>
                <button
                  type="button"
                  aria-label={`Quitar ${r.name} de recientes`}
                  onClick={() => onForgetRecent(r.path)}
                  className="absolute right-1 top-1 grid size-7 place-items-center rounded-md text-muted-foreground opacity-0 hover:text-foreground focus-visible:opacity-100 group-hover:opacity-100"
                >
                  <X className="size-3.5" />
                </button>
              </span>
            ))}
          </div>
        </nav>
      ) : null}
    </div>
  );
}

function FolderScreen({ folder, listing, thumbs, active, onChoose }: { folder: string | null; listing: FolderListing | null; thumbs: string[]; active: boolean; onChoose: () => void }): React.JSX.Element {
  return (
    <section aria-label="Carpeta de fotos" className="relative">
      <div
        aria-hidden="true"
        className="pointer-events-none absolute -inset-6 -z-10 rounded-[40px] opacity-60 blur-3xl transition-opacity"
        style={{ background: 'radial-gradient(60% 60% at 30% 40%, color-mix(in srgb, var(--accent) 22%, transparent), transparent 70%), radial-gradient(50% 60% at 80% 70%, color-mix(in srgb, #5b7cff 18%, transparent), transparent 70%)', opacity: folder ? 0.9 : 0.5 }}
      />
      <button
        type="button"
        onClick={onChoose}
        aria-label={folder ? 'Cambiar la carpeta de fotos' : 'Elegir la carpeta de fotos'}
        className={cn(
          'group relative block aspect-video max-h-[38vh] w-full overflow-hidden rounded-2xl border bg-surface text-left transition-[border-color,box-shadow] duration-200',
          folder ? 'border-border' : 'border-dashed border-border hover:border-accent',
          active && 'border-accent shadow-[0_0_0_4px_color-mix(in_srgb,var(--accent)_30%,transparent)]',
        )}
      >
        {folder ? (
          <>
            <div className="absolute inset-0 grid grid-cols-4 grid-rows-3 gap-1 bg-background p-1">
              {Array.from({ length: 9 }, (_, i) => {
                const src = thumbs[i];
                const cls = i === 0 ? 'col-span-2 row-span-2' : '';
                return src ? (
                  <img key={src} src={fileUrl(src)} alt="" className={cn('pop-in size-full rounded-lg object-cover', cls)} style={{ animationDelay: `${i * 50}ms` }} />
                ) : (
                  <div key={i} className={cn('breathe rounded-lg bg-raised', cls)} />
                );
              })}
            </div>
            <div className="absolute inset-x-0 bottom-0 flex items-end justify-between gap-4 bg-gradient-to-t from-black/85 via-black/45 to-transparent px-6 pb-5 pt-16 text-white">
              <div className="min-w-0">
                <div className="truncate font-display text-2xl font-semibold tracking-tight">{baseName(folder)}</div>
                <div className="text-sm text-white/80">{listing ? `${plural(listing.photos.length, 'foto', 'fotos')} y ${plural(listing.videos.length, 'vídeo', 'vídeos')}` : 'Mirando la carpeta…'}</div>
              </div>
              <span className="shrink-0 rounded-lg bg-white/15 px-3 py-2 text-sm backdrop-blur group-hover:bg-white/25">Cambiar</span>
            </div>
          </>
        ) : (
          <span className="absolute inset-0 flex flex-col items-center justify-center gap-4 px-8 text-center">
            <span className="grid size-16 place-items-center rounded-full bg-raised text-accent-text transition-transform group-hover:scale-105">
              <Images className="size-7" />
            </span>
            <span className="font-display text-2xl font-semibold tracking-tight">Arrastra aquí la carpeta de tus fotos</span>
            <span className="text-sm text-muted-foreground">o pulsa para elegirla. Vale con fotos y vídeos mezclados.</span>
          </span>
        )}
      </button>
    </section>
  );
}
