import { ArrowLeft, Download, Pause, Play, Save, Shuffle } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ExportDialog } from '@/components/ExportDialog';
import { Filmstrip, type StripItem } from '@/components/Filmstrip';
import { Scrubber } from '@/components/Scrubber';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { clock } from '@/lib/format';
import type { Theme } from '@/lib/theme';
import type { Loaded } from '@/lib/types';
import { Player, type PlayerStats } from '@/player/Player';

interface Props {
  loaded: Loaded;
  theme: Theme;
  toggleTheme: () => void;
  onHome: () => void;
  onSave: () => void;
  onVary: () => void;
  canVary: boolean;
  openExport: boolean;
  onExportOpenChange: (open: boolean) => void;
}

declare global {
  interface Window {
    __muninn?: { stats: () => PlayerStats | null; seek: (t: number) => void; play: () => void; pause: () => void; time: () => number; duration: () => number };
  }
}

export function Editor({ loaded, theme, toggleTheme, onHome, onSave, onVary, canVary, openExport, onExportOpenChange }: Props): React.JSX.Element {
  const { project, preview } = loaded;
  const film = project.films[0]!;
  const plan = preview.plan;
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const glowRef = useRef<HTMLCanvasElement>(null);
  const playerRef = useRef<Player | null>(null);
  const [time, setTime] = useState(0);
  const [playing, setPlaying] = useState(false);
  const [hasPlayed, setHasPlayed] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const lastGlow = useRef(0);

  const fps = plan.fps.num / plan.fps.den;
  const duration = plan.totalFrames / fps;

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) {
      return;
    }
    let player: Player;
    try {
      player = new Player(canvas, plan, preview.audio, {
        onTick: (t, p) => {
          setTime(t);
          setPlaying(p);
          if (p) {
            setHasPlayed(true);
          }
        },
        onFrame: (frame) => {
          const glow = glowRef.current;
          const now = performance.now();
          if (glow && (now - lastGlow.current > 220 || frame === 0)) {
            lastGlow.current = now;
            glow.getContext('2d')?.drawImage(canvas, 0, 0, glow.width, glow.height);
          }
        },
      });
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      return;
    }
    playerRef.current = player;
    // Start on a frame with something to see: the very first one is the fade from black.
    player.seek(Math.min(1.6, player.duration / 2));
    window.__muninn = {
      stats: () => player.stats,
      seek: (t) => player.seek(t),
      play: () => player.play(),
      pause: () => player.pause(),
      time: () => player.currentTime,
      duration: () => player.duration,
    };
    return () => {
      player.dispose();
      playerRef.current = null;
    };
  }, [plan, preview.audio]);

  const clipStarts = useMemo(() => plan.clips.map((c) => c.startFrame / fps), [plan, fps]);
  const items = useMemo<StripItem[]>(() => {
    const firstPhoto = film.tracks.visual.find((c) => c.kind === 'photo');
    return plan.clips.map((c) => ({
      id: c.id,
      kind: c.id === 'intro' ? 'intro' : c.kind,
      start: c.startFrame / fps,
      seconds: c.frames / fps,
      thumbnail: preview.thumbnails[c.id] ?? (c.id === 'intro' && firstPhoto ? (preview.thumbnails[firstPhoto.id] ?? null) : null),
    }));
  }, [plan, film, preview.thumbnails, fps]);

  const currentId = useMemo(() => {
    let id: string | null = items[0]?.id ?? null;
    for (const it of items) {
      if (it.start <= time + 0.001) {
        id = it.id;
      }
    }
    return id;
  }, [items, time]);

  const chapter = useMemo(() => {
    let found: string | null = null;
    for (const c of film.chapters) {
      if (c.time <= time + 0.05) {
        found = c.title;
      }
    }
    return found;
  }, [film.chapters, time]);

  useEffect(() => {
    if (openExport) {
      playerRef.current?.pause();
    }
  }, [openExport]);

  const toggle = useCallback(() => playerRef.current?.toggle(), []);
  const seekClip = useCallback(
    (dir: 1 | -1) => {
      const i = items.findIndex((it) => it.id === currentId);
      const here = items[i];
      const target = dir === 1 ? items[i + 1] : here && time - here.start > 1 ? here : items[i - 1];
      if (target) {
        playerRef.current?.seek(target.start + 0.01);
      }
    },
    [items, currentId, time],
  );

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      const t = e.target as HTMLElement | null;
      if (t && (t.tagName === 'INPUT' || t.getAttribute('role') === 'slider')) {
        return;
      }
      if (document.querySelector('[role=dialog]')) {
        return;
      }
      if (e.key === ' ') {
        e.preventDefault();
        (document.activeElement as HTMLElement | null)?.blur();
        toggle();
      } else if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
        e.preventDefault();
        if (e.shiftKey) {
          seekClip(e.key === 'ArrowRight' ? 1 : -1);
        } else {
          playerRef.current?.seek((playerRef.current?.currentTime ?? 0) + (e.key === 'ArrowRight' ? 5 : -5));
        }
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
        e.preventDefault();
        onSave();
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'e') {
        e.preventDefault();
        onExportOpenChange(true);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [toggle, seekClip, onSave, onExportOpenChange]);

  return (
    <div className="screen-in flex h-full flex-col">
      <header className="flex h-16 shrink-0 items-center justify-between gap-4 px-6">
        <div className="flex min-w-0 items-center gap-3">
          <Tip label="Volver al inicio">
            <Button variant="ghost" size="icon" onClick={onHome} aria-label="Volver al inicio">
              <ArrowLeft />
            </Button>
          </Tip>
          <h1 className="truncate font-display text-xl font-semibold tracking-tight">{project.name}</h1>
        </div>
        <div className="flex items-center gap-2">
          <Tip label="Otra versión con las mismas fotos y música">
            <Button variant="outline" onClick={onVary} disabled={!canVary}>
              <Shuffle /> Variar
            </Button>
          </Tip>
          <Tip label="Guardar proyecto" shortcut="Ctrl+S">
            <Button variant="outline" onClick={onSave}>
              <Save /> Guardar
            </Button>
          </Tip>
          <Tip label="Crear el vídeo" shortcut="Ctrl+E">
            <Button variant="primary" onClick={() => onExportOpenChange(true)}>
              <Download /> Exportar
            </Button>
          </Tip>
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      <main className="relative flex min-h-0 flex-1 flex-col items-center justify-center px-8">
        <div className="relative flex min-h-0 w-full flex-1 items-center justify-center">
          <div className="group relative max-h-full max-w-full" style={{ aspectRatio: `${plan.width} / ${plan.height}`, height: '100%' }}>
            <canvas
              ref={glowRef}
              width={32}
              height={18}
              aria-hidden="true"
              className="pointer-events-none absolute -inset-[8%] -z-10 h-[116%] w-[116%] rounded-[48px] blur-[56px] saturate-150 transition-opacity"
              style={{ opacity: 'var(--glow-opacity)' }}
            />
            <canvas
              ref={canvasRef}
              onClick={toggle}
              aria-label="Vista previa de la película"
              className="size-full cursor-pointer rounded-2xl bg-black shadow-2xl ring-1 ring-white/10"
            />
            {!playing && !error ? (
              <button
                type="button"
                onClick={toggle}
                aria-label="Reproducir"
                className={`absolute bottom-6 left-1/2 grid size-14 -translate-x-1/2 place-items-center rounded-full bg-black/55 text-white backdrop-blur-md transition-[transform,opacity] hover:scale-105 focus-visible:opacity-100 ${hasPlayed ? 'opacity-0 group-hover:opacity-100' : 'pop-in'}`}
              >
                <Play className="ml-0.5 size-6 fill-current" />
              </button>
            ) : null}
            {error ? <p className="absolute inset-0 grid place-items-center p-8 text-center text-sm text-destructive">No se puede mostrar la vista previa. {error}</p> : null}
          </div>
        </div>

        <div className="mt-4 flex h-16 w-full max-w-[1100px] shrink-0 items-center gap-4">
          <Tip label={playing ? 'Pausa' : 'Reproducir'} shortcut="Espacio">
            <Button variant="secondary" size="icon" onClick={toggle} aria-label={playing ? 'Pausa' : 'Reproducir'}>
              {playing ? <Pause className="fill-current" /> : <Play className="fill-current" />}
            </Button>
          </Tip>
          <span className="w-[108px] shrink-0 text-sm tabular text-muted-foreground">
            <span className="text-foreground">{clock(time)}</span> / {clock(duration)}
          </span>
          <div className="min-w-0 flex-1">
            <Scrubber duration={duration} time={time} chapters={film.chapters} clipStarts={clipStarts} onSeek={(t) => playerRef.current?.seek(t)} />
          </div>
          <span className="w-[260px] shrink-0 truncate text-right text-sm text-muted-foreground" title={chapter ?? undefined}>
            {chapter ?? ''}
          </span>
        </div>
      </main>

      <footer className="h-[104px] shrink-0 px-6">
        <Filmstrip items={items} currentId={currentId} onSelect={(it) => playerRef.current?.seek(it.start + 0.01)} />
      </footer>

      <ExportDialog open={openExport} onOpenChange={onExportOpenChange} project={project} />
    </div>
  );
}
