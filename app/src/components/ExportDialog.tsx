import { ArrowDown, ArrowUp, CheckCircle2, Disc3, FolderOpen, Plus, Printer, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { fileSize } from '@/lib/edit';
import { DEFAULT_CUSTOM, FORMATS, KEEPS_VIDEO, PROFILES, extensionOf, isVertical, settingsFor, suffixFor, type CustomChoice, type FormatId, type FpsChoice, type ProfileId, type QualityChoice, type SizeChoice } from '@/lib/exportProfiles';
import { BurnPanel } from '@/components/BurnPanel';
import { ExtrasPanel } from '@/components/ExtrasPanel';
import { MenuEditor } from '@/components/MenuEditor';
import { cleanMenu, DEFAULT_MENU, type MenuCustomization } from '@/lib/disc';
import { useThemes } from '@/lib/themes';
import { clock } from '@/lib/format';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project, ProjectReply } from '@/lib/types';
import { cn } from '@/lib/utils';

type Phase = { name: 'config' } | { name: 'running'; stage: string; done: number; total: number; fps: number; started: number; film?: number; films?: number } | { name: 'done'; path: string; seconds: number; extra?: string[] } | { name: 'error'; message: string };

interface Estimate {
  films: { name: string; seconds: number; bytes: number }[];
  bytes: number;
  media: { key: string; name: string; usableBytes: number } | null;
  fits: boolean;
  warnings: string[];
}

interface OtherFilm {
  path: string;
  name: string;
  seconds: number;
}

const DISC_STEPS: { id: string; label: string; weight: number }[] = [
  { id: 'render', label: 'Dibujando la película', weight: 0.35 },
  { id: 'encode', label: 'Preparándola para el disco', weight: 0.35 },
  { id: 'menus', label: 'Dibujando los menús', weight: 0.05 },
  { id: 'authoring', label: 'Montando el disco', weight: 0.15 },
  { id: 'verify', label: 'Comprobando que funciona', weight: 0.1 },
];

function Finished({ title, path, seconds, extra, onClose, action, more }: { title: string; path: string; seconds: number; extra?: string[]; onClose: () => void; action?: { label: string; icon: React.ReactNode; onClick: () => void }; more?: React.ReactNode }): React.JSX.Element {
  return (
    <div className="space-y-6">
      <h3 className="font-display text-xl font-semibold tracking-tight">{title}</h3>
      <div className="flex items-start gap-3">
        <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
        <div className="min-w-0">
          <p className="break-all text-sm select-text">{path}</p>
          <p className="text-sm text-muted-foreground">Ha tardado {clock(seconds)}.</p>
          {extra?.map((w) => (
            <p key={w} className="mt-1 text-sm text-accent-text">
              {w}
            </p>
          ))}
          {more}
        </div>
      </div>
      <div className="flex justify-end gap-2">
        <Button variant="ghost" onClick={onClose}>
          Cerrar
        </Button>
        <Button variant={action ? 'secondary' : 'primary'} onClick={() => window.muninn.showInFolder(path)}>
          <FolderOpen /> Abrir carpeta
        </Button>
        {action ? (
          <Button variant="primary" onClick={action.onClick}>
            {action.icon} {action.label}
          </Button>
        ) : null}
      </div>
    </div>
  );
}

function Failed({ message, onClose, onRetry }: { message: string; onClose: () => void; onRetry: () => void }): React.JSX.Element {
  return (
    <div className="space-y-6">
      <p className="text-sm text-destructive select-text">No ha podido crearse. {message}</p>
      <div className="flex justify-end gap-2">
        <Button variant="ghost" onClick={onClose}>
          Cerrar
        </Button>
        <Button variant="secondary" onClick={onRetry}>
          Volver a intentarlo
        </Button>
      </div>
    </div>
  );
}

// ---- MP4 ----

function Mp4Panel({ project, onClose, setBusy }: { project: Project; onClose: () => void; setBusy: (b: boolean) => void }): React.JSX.Element {
  const [profile, setProfile] = useState<ProfileId>('hq');
  const [custom, setCustom] = useState<CustomChoice>(DEFAULT_CUSTOM);
  const settings = settingsFor(profile, custom);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [unavailable, setUnavailable] = useState<string[]>([]);
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  useEffect(() => {
    let alive = true;
    void rpc<{ formats: { id: string; available: boolean }[] }>('export.formats', {})
      .promise.then((r) => alive && setUnavailable(r.formats.filter((f) => !f.available).map((f) => f.id)))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);

  // 8K and HDR10 are checked against this machine (memory, encoder) as soon as they are chosen, not half an hour into the export.
  const [limits, setLimits] = useState<{ ok: boolean; problems: string[]; warnings: string[] } | null>(null);
  const heavy = settings.resolution === '4320p' || settings.hdr === true;
  useEffect(() => {
    if (!heavy) {
      setLimits(null);
      return;
    }
    let alive = true;
    void window.muninn.appInfo().then((info) =>
      rpc<{ ok: boolean; problems: string[]; warnings: string[] }>('render.limits', { project, resolution: settings.resolution, codec: settings.codec, hw: info.hw, hdr: settings.hdr === true, format: settings.format })
        .promise.then((r) => alive && setLimits(r))
        .catch(() => undefined),
    );
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [heavy, settings.resolution, settings.codec, settings.hdr, settings.format]);

  const start = async (): Promise<void> => {
    if (limits && !limits.ok) {
      toast.error('Este equipo no puede hacer esta exportación', { description: limits.problems.join(' ') });
      return;
    }
    const out = await window.muninn.pickExportPath((project.name || 'Mi película') + suffixFor(profile), extensionOf(settings.format));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'preparing', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ videoPath: string; seconds: number }>('render.start', { project, out, resolution: settings.resolution, hw: info.hw, codec: settings.codec, crf: settings.crf, fps: settings.fps, loudness: settings.loudness, format: settings.format, hdr: settings.hdr === true }, (p: ProgressEvent) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      setPhase({ name: 'done', path: r.videoPath, seconds: (Date.now() - started) / 1000 });
      toast.success('Película exportada');
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'config' });
        toast('Exportación cancelada');
      } else {
        setPhase({ name: 'error', message: errorMessage(e) });
      }
    }
  };

  if (phase.name === 'running') {
    const fraction = phase.stage === 'rendering' && phase.total > 0 ? 0.1 + 0.88 * (phase.done / phase.total) : phase.stage === 'preparing' && phase.total > 0 ? 0.1 * (phase.done / phase.total) : phase.stage === 'done' ? 1 : 0.02;
    const eta = phase.stage === 'rendering' && phase.fps > 0 ? (phase.total - phase.done) / phase.fps : null;
    return (
      <div className="space-y-5">
        <div>
          <p className="font-medium" aria-live="polite">
            {phase.stage === 'rendering' ? 'Dibujando las imágenes…' : 'Preparando las fotos y los vídeos…'}
          </p>
          <p className="text-sm text-muted-foreground tabular">{phase.stage === 'rendering' ? `Imagen ${phase.done} de ${phase.total}${eta !== null ? ` · quedan unos ${clock(eta)}` : ''}` : phase.total > 0 ? `${phase.done} de ${phase.total}` : 'Un momento…'}</p>
        </div>
        <Progress value={fraction} label="Progreso de la exportación" />
        <div className="flex justify-end">
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            Cancelar
          </Button>
        </div>
      </div>
    );
  }
  if (phase.name === 'done') {
    return <Finished title="Tu película está lista" path={phase.path} seconds={phase.seconds} onClose={onClose} />;
  }
  if (phase.name === 'error') {
    return <Failed message={phase.message} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} />;
  }
  const set = <K extends keyof CustomChoice>(key: K, value: CustomChoice[K]): void => setCustom((c) => ({ ...c, [key]: value }));
  return (
    <div className="space-y-5">
      <div role="radiogroup" aria-label="Para qué quieres la película" className="space-y-1.5">
        {PROFILES.map((p) => {
          const on = p.id === profile;
          return (
            <button
              key={p.id}
              type="button"
              role="radio"
              aria-checked={on}
              onClick={() => setProfile(p.id)}
              className={cn('flex w-full items-start gap-3 rounded-lg px-3 py-2 text-left transition-colors', on ? 'bg-raised shadow-[0_0_0_1.5px_var(--accent)]' : 'hover:bg-raised/60')}
            >
              <span aria-hidden className={cn('mt-1 size-4 shrink-0 rounded-full border-2', on ? 'border-accent bg-accent shadow-[inset_0_0_0_3px_var(--raised)]' : 'border-border')} />
              <span className="min-w-0">
                <span className="block text-sm font-medium">{p.title}</span>
                <span className="block text-xs text-muted-foreground">{p.hint}</span>
              </span>
            </button>
          );
        })}
      </div>
      {profile === 'custom' ? (
        <div className="space-y-3 rounded-lg border border-border p-3">
          <div className="space-y-1.5">
            <div className="text-sm font-medium">Tamaño</div>
            <Segmented<SizeChoice> label="Tamaño" value={custom.size} onChange={(v) => setCustom((c) => ({ ...c, size: v, ...(v === '4320p' ? { codec: 'hevc' as const, format: KEEPS_VIDEO.includes(c.format) ? c.format : ('mp4' as const) } : {}) }))} options={[{ value: '720p', label: 'HD' }, { value: '1080p', label: 'Full HD' }, { value: '2160p', label: '4K' }, { value: '4320p', label: '8K' }, ...(project.output.height >= project.output.width ? [] : [{ value: '1080x1920' as const, label: 'Vertical' }])]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">Fotogramas por segundo</div>
            <Segmented<FpsChoice> label="Fotogramas por segundo" value={custom.fps} onChange={(v) => set('fps', v)} options={[{ value: 'same', label: 'Los de la película' }, { value: '24', label: '24' }, { value: '30', label: '30' }, { value: '60', label: '60' }]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">Calidad</div>
            <Segmented<QualityChoice> label="Calidad" value={custom.quality} onChange={(v) => set('quality', v)} options={[{ value: 'light', label: 'Ligera' }, { value: 'good', label: 'Buena' }, { value: 'max', label: 'Máxima' }]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">Tipo de archivo</div>
            <select aria-label="Tipo de archivo" value={custom.format} onChange={(e) => set('format', e.target.value as FormatId)} className="h-10 w-full rounded-lg border border-border bg-raised px-3 text-sm">
              {FORMATS.filter((f) => !unavailable.includes(f.id)).map((f) => (
                <option key={f.id} value={f.id}>
                  {f.label} (.{f.extension})
                </option>
              ))}
            </select>
            <p className="text-xs text-muted-foreground">{FORMATS.find((f) => f.id === custom.format)?.hint}</p>
          </div>
          {KEEPS_VIDEO.includes(custom.format) ? (
            <div className="space-y-1.5">
              <div className="text-sm font-medium">Formato de vídeo</div>
              <Segmented<'h264' | 'hevc'> label="Formato de vídeo" value={custom.codec} onChange={(v) => set('codec', v)} options={[{ value: 'h264', label: 'H.264 (el más compatible)' }, { value: 'hevc', label: 'HEVC (más pequeño)' }]} />
            </div>
          ) : null}
          {KEEPS_VIDEO.includes(custom.format) && custom.codec === 'hevc' ? (
            <label className="flex items-center justify-between gap-4" data-testid="hdr-row">
              <span>
                <span className="block text-sm font-medium">HDR10</span>
                <span className="block text-xs text-muted-foreground">Para teles y móviles con HDR. Usa 10 bits y el color BT.2020.</span>
              </span>
              <Switch checked={custom.hdr} onCheckedChange={(on) => set('hdr', on)} aria-label="HDR10" />
            </label>
          ) : null}
          {limits && (limits.problems.length > 0 || limits.warnings.length > 0) ? (
            <ul className="space-y-1 text-xs" data-testid="export-limits">
              {limits.problems.map((m) => (
                <li key={m} className="text-destructive">
                  {m}
                </li>
              ))}
              {limits.warnings.map((m) => (
                <li key={m} className="text-muted-foreground">
                  {m}
                </li>
              ))}
            </ul>
          ) : null}
        </div>
      ) : null}
      {isVertical(settings.resolution) ? <p className="text-xs text-muted-foreground">Las fotos horizontales se ven enteras sobre un fondo borroso, y el zoom sigue a las caras.</p> : null}
      <div className="sticky -bottom-8 -mx-8 -mb-8 flex justify-end gap-2 rounded-b-xl border-t border-border bg-surface px-8 py-4">
        <Button variant="ghost" onClick={onClose}>
          Ahora no
        </Button>
        <Button variant="primary" onClick={() => void start()}>
          Elegir dónde guardar
        </Button>
      </div>
    </div>
  );
}

// ---- Discs (Blu-ray, DVD, AVCHD) ----

type DiscKind = 'bluray' | 'dvd';
type DiscFormatId = 'bd' | 'uhd' | 'dvd' | 'avchd';

interface DiscEntry {
  key: string;
  name: string;
  seconds: number;
  /** The film being edited travels as a project object; the others as files. */
  path?: string;
}

function songsOf(project: Project): string[] {
  return [...new Set(project.films.flatMap((f) => f.tracks.audio.flatMap((t) => t.songs.map((s) => s.file))))];
}

function DiscPanel({ kind, project, onClose, setBusy, setWide }: { kind: DiscKind; project: Project; onClose: () => void; setBusy: (b: boolean) => void; setWide: (wide: boolean) => void }): React.JSX.Element {
  const [format, setFormat] = useState<DiscFormatId>(kind === 'bluray' ? 'bd' : 'dvd');
  const [title, setTitle] = useState(project.name || 'Mi película');
  const [entries, setEntries] = useState<DiscEntry[]>([{ key: 'current', name: project.name, seconds: 0 }]);
  const [menu, setMenu] = useState<MenuCustomization>({ ...DEFAULT_MENU, animated: kind === 'bluray' });
  const themes = useThemes();
  const themeMenu = themes.find((t) => t.id === project.films[0]?.theme)?.menuTemplate;
  const menuTouched = useRef(false);
  // The film's theme picks the menu template to start with, until the user chooses one.
  useEffect(() => {
    if (themeMenu && !menuTouched.current) {
      setMenu((m) => (m.template === themeMenu ? m : { ...m, template: themeMenu }));
    }
  }, [themeMenu]);
  const [step, setStep] = useState<'config' | 'menu'>('config');
  const [estimate, setEstimate] = useState<Estimate | null>(null);
  const [estimating, setEstimating] = useState(false);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [burning, setBurning] = useState(false);
  const [existingIso, setExistingIso] = useState<string | null>(null);
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  const hasMenu = format !== 'avchd';
  useEffect(() => setWide(step === 'menu' && phase.name === 'config'), [step, phase.name, setWide]);
  useEffect(() => () => setWide(false), [setWide]);

  const filmsParam = React.useMemo(() => entries.map((e) => (e.path ? { path: e.path } : { project })), [project, entries]);
  const filmNames = entries.map((e) => (e.key === 'current' ? project.name : e.name));

  useEffect(() => {
    let alive = true;
    setEstimating(true);
    const timer = window.setTimeout(() => {
      rpc<Estimate>('disc.estimate', { films: filmsParam, format })
        .promise.then((r) => alive && setEstimate(r))
        .catch(() => alive && setEstimate(null))
        .finally(() => alive && setEstimating(false));
    }, 250);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [filmsParam, format]);

  const addOther = async (): Promise<void> => {
    const path = await window.muninn.pickProject();
    if (!path || entries.some((o) => o.path === path)) {
      return;
    }
    try {
      const r = await rpc<ProjectReply>('project.open', { path }).promise;
      setEntries((prev) => [...prev, { key: path, path, name: r.project.name, seconds: r.plan.duration }]);
    } catch (e) {
      toast.error('No se ha podido abrir esa película', { description: errorMessage(e) });
    }
  };
  const move = (i: number, delta: number): void =>
    setEntries((prev) => {
      const next = [...prev];
      const j = i + delta;
      if (j < 0 || j >= next.length) {
        return prev;
      }
      [next[i], next[j]] = [next[j]!, next[i]!];
      return next;
    });

  const start = async (): Promise<void> => {
    const out = await window.muninn.pickIsoPath(title || 'Mi película');
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'render', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ isoPath: string; problems: string[]; warnings: string[] }>('disc.start', { films: filmsParam, out, title, format, hw: info.hw, menu: hasMenu ? cleanMenu({ ...menu, animated: !!menu.animated && format === 'bd' }) : undefined }, (p: ProgressEvent & { film?: number; films?: number }) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started, film: p.film, films: p.films });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      if (r.problems.length > 0) {
        setPhase({ name: 'error', message: `El disco se ha creado, pero la comprobación ha encontrado problemas: ${r.problems.join(' · ')}` });
      } else {
        setPhase({ name: 'done', path: r.isoPath, seconds: (Date.now() - started) / 1000, extra: r.warnings });
        toast.success('Disco creado');
      }
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'config' });
        toast('Creación del disco cancelada');
      } else {
        setPhase({ name: 'error', message: errorMessage(e) });
      }
    }
  };

  const printArtwork = async (isoPath: string): Promise<void> => {
    const outDir = isoPath.replace(/[\\/][^\\/]*$/, '');
    try {
      const r = await rpc<{ files: string[] }>('disc.artwork', { project, outDir, what: 'both', template: menu.template, title, case: kind === 'dvd' ? 'dvd' : 'bd' }).promise;
      toast.success('Etiqueta y carátula guardadas', { description: 'Están junto al disco, en PDF a tamaño real.' });
      window.muninn.showInFolder(r.files[0] ?? isoPath);
    } catch (e) {
      toast.error('No se han podido crear', { description: errorMessage(e) });
    }
  };

  if (phase.name === 'running') {
    const at = Math.max(0, DISC_STEPS.findIndex((x) => x.id === phase.stage));
    const within = phase.total > 0 ? Math.min(1, phase.done / phase.total) : 0;
    const base = DISC_STEPS.slice(0, at).reduce((s, x) => s + x.weight, 0);
    const fraction = phase.stage === 'done' ? 1 : base + (DISC_STEPS[at]?.weight ?? 0) * within;
    return (
      <div className="space-y-5">
        <ol className="space-y-2" aria-live="polite">
          {DISC_STEPS.map((step, i) => (
            <li key={step.id} className={cn('flex items-center gap-3 text-sm', i < at ? 'text-muted-foreground' : i === at ? 'font-medium text-foreground' : 'text-muted-foreground/60')}>
              {i < at ? <CheckCircle2 className="size-4 text-accent-text" /> : <span className={cn('size-4 rounded-full border-2', i === at ? 'breathe border-accent' : 'border-border')} />}
              {step.label}
              {i === at && phase.stage === 'render' && phase.total > 0 ? <span className="ml-auto text-xs text-muted-foreground tabular">{Math.round(within * 100)} %</span> : null}
              {i === at && phase.films && phase.films > 1 ? <span className="ml-auto text-xs text-muted-foreground tabular">película {(phase.film ?? 0) + 1} de {phase.films}</span> : null}
            </li>
          ))}
        </ol>
        <Progress value={fraction} label="Progreso del disco" />
        <p className="text-xs text-muted-foreground">Esto tarda un buen rato. Puedes dejar el ordenador trabajando.</p>
        <div className="flex justify-end">
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            Cancelar
          </Button>
        </div>
      </div>
    );
  }
  if (existingIso) {
    return <BurnPanel iso={existingIso} onClose={onClose} onBack={() => setExistingIso(null)} setBusy={setBusy} />;
  }
  if (phase.name === 'done' && burning) {
    return <BurnPanel iso={phase.path} onClose={onClose} onBack={() => setBurning(false)} setBusy={setBusy} />;
  }
  if (phase.name === 'done') {
    return (
      <Finished
        title="Tu disco está listo"
        path={phase.path}
        seconds={phase.seconds}
        extra={phase.extra}
        onClose={onClose}
        action={{ label: 'Grabar en disco', icon: <Disc3 />, onClick: () => setBurning(true) }}
        more={
          <button type="button" onClick={() => void printArtwork(phase.path)} className="mt-2 flex items-center gap-1.5 text-sm text-muted-foreground hover:text-foreground">
            <Printer className="size-4" /> Crear la etiqueta y la carátula para imprimir
          </button>
        }
      />
    );
  }
  if (phase.name === 'error') {
    return <Failed message={phase.message} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} />;
  }

  if (step === 'menu' && hasMenu) {
    return (
      <div className="space-y-5">
        <MenuEditor films={filmsParam} title={title} value={menu} onChange={(m) => { menuTouched.current = true; setMenu(m); }} format={format === 'bd' ? 'bd' : format === 'uhd' ? 'uhd' : 'dvd'} songs={songsOf(project)} filmNames={filmNames} />
        <div className="sticky -bottom-8 -mx-8 -mb-8 flex items-center justify-between gap-3 rounded-b-xl border-t border-border bg-surface px-8 py-4">
          <span className="text-xs text-muted-foreground">{estimate && estimate.media ? `Ocupará unos ${fileSize(estimate.bytes)} · ${estimate.media.name}` : ''}</span>
          <div className="flex gap-2">
            <Button variant="ghost" onClick={() => setStep('config')}>
              Atrás
            </Button>
            <Button variant="primary" disabled={!!estimate && !estimate.media} onClick={() => void start()}>
              Crear el disco
            </Button>
          </div>
        </div>
      </div>
    );
  }

  const formats: { value: DiscFormatId; label: string }[] = kind === 'bluray' ? [{ value: 'bd', label: 'Blu-ray Full HD' }, { value: 'uhd', label: '4K Ultra HD' }] : [{ value: 'dvd', label: 'DVD con menú' }, { value: 'avchd', label: 'AVCHD (alta definición)' }];
  const hints: Record<DiscFormatId, string> = {
    bd: 'Se ve en cualquier reproductor de Blu-ray.',
    uhd: 'Hace falta un reproductor 4K Ultra HD. Tarda bastante más en prepararse.',
    dvd: 'Se ve en cualquier reproductor de DVD, con calidad de definición estándar.',
    avchd: 'Alta definición en un DVD normal, pero sin menús: el reproductor enseña su lista. No todos los reproductores lo leen.',
  };
  return (
    <div className="space-y-5">
      <div className="space-y-2">
        <div className="text-sm font-medium">{kind === 'bluray' ? 'Calidad del disco' : 'Tipo de disco'}</div>
        <Segmented label="Tipo de disco" value={format} onChange={setFormat} options={formats} />
        <p className="text-xs text-muted-foreground">{hints[format]}</p>
      </div>
      <div className="space-y-2">
        <label className="text-sm font-medium" htmlFor="disc-title">
          Título del disco
        </label>
        <Input id="disc-title" className="w-full" value={title} onChange={(e) => setTitle(e.target.value)} placeholder="Mi película" />
      </div>
      <div className="space-y-2">
        <div className="text-sm font-medium">Películas del disco</div>
        <ul className="space-y-1.5">
          {entries.map((o, i) => (
            <li key={o.key} className="flex h-10 items-center gap-2 rounded-lg bg-raised px-3 text-sm">
              <Disc3 className={cn('size-4', o.key === 'current' ? 'text-accent-text' : 'text-muted-foreground')} />
              <span className="min-w-0 flex-1 truncate">{filmNames[i]}</span>
              {o.key === 'current' ? <span className="text-xs text-muted-foreground">esta película</span> : <span className="text-xs text-muted-foreground tabular">{clock(o.seconds)}</span>}
              {entries.length > 1 ? (
                <>
                  <button type="button" aria-label={`Subir ${filmNames[i]}`} disabled={i === 0} onClick={() => move(i, -1)} className="grid size-6 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
                    <ArrowUp className="size-3.5" />
                  </button>
                  <button type="button" aria-label={`Bajar ${filmNames[i]}`} disabled={i === entries.length - 1} onClick={() => move(i, 1)} className="grid size-6 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
                    <ArrowDown className="size-3.5" />
                  </button>
                </>
              ) : null}
              {o.key !== 'current' ? (
                <button type="button" aria-label={`Quitar ${o.name}`} onClick={() => setEntries((prev) => prev.filter((x) => x.key !== o.key))} className="grid size-6 place-items-center rounded text-muted-foreground hover:text-destructive">
                  <X className="size-3.5" />
                </button>
              ) : null}
            </li>
          ))}
        </ul>
        <Button variant="ghost" onClick={() => void addOther()}>
          <Plus /> Añadir otra película…
        </Button>
      </div>
      <div className={cn('min-h-[52px] rounded-lg border px-3 py-2.5 text-sm', estimate && !estimate.fits ? 'border-destructive/50' : 'border-border')} aria-live="polite">
        {estimating && !estimate ? (
          <span className="text-muted-foreground">Calculando lo que ocupará…</span>
        ) : estimate ? (
          <>
            <p>
              Ocupará unos <strong className="font-semibold tabular">{fileSize(estimate.bytes)}</strong>
              {estimate.media ? <> y cabe en un <strong className="font-semibold">{estimate.media.name}</strong>.</> : <>. No cabe en ningún disco.</>}
            </p>
            {estimate.warnings.map((w) => (
              <p key={w} className="mt-1 text-xs text-accent-text">
                {w}
              </p>
            ))}
          </>
        ) : (
          <span className="text-muted-foreground">No se ha podido calcular el tamaño.</span>
        )}
      </div>
      <div className="flex justify-end gap-2">
        <Button variant="ghost" onClick={onClose}>
          Ahora no
        </Button>
        {hasMenu ? (
          <Button variant="primary" disabled={!!estimate && !estimate.media} onClick={() => setStep('menu')}>
            Siguiente: el menú
          </Button>
        ) : (
          <Button variant="primary" disabled={!!estimate && !estimate.media} onClick={() => void start()}>
            Crear el disco
          </Button>
        )}
      </div>
      {kind === 'bluray' ? (
        <button type="button" onClick={() => void window.muninn.pickIsoFile().then((p) => p && setExistingIso(p))} className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground">
          <Disc3 className="size-3.5" /> ¿Ya tienes la imagen? Grabar un fichero .iso
        </button>
      ) : null}
    </div>
  );
}

export function ExportDialog({ open, onOpenChange, project }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project }): React.JSX.Element {
  const [tab, setTab] = useState<'mp4' | 'bluray' | 'dvd' | 'more'>('mp4');
  const [busy, setBusy] = useState(false);
  const [wide, setWide] = useState(false);
  const close = (): void => onOpenChange(false);
  return (
    <Dialog open={open} onOpenChange={(o) => (busy ? undefined : onOpenChange(o))}>
      <DialogContent title="Exportar película" description={busy ? undefined : 'Elige dónde quieres ver tu película.'} closable={!busy} onEscapeKeyDown={(e) => (document.activeElement?.getAttribute('role') === 'application' ? e.preventDefault() : undefined)} className={cn('max-h-[calc(100vh-48px)] overflow-y-auto transition-[width] duration-200', wide ? 'w-[min(1080px,calc(100vw-48px))]' : 'w-[min(580px,calc(100vw-48px))]')}>
        {!busy && !wide ? (
          <Segmented label="Formato" className="mb-6 w-full [&>button]:flex-1 [&>button]:px-2" value={tab} onChange={setTab} options={[{ value: 'mp4', label: 'Vídeo MP4' }, { value: 'bluray', label: 'Blu-ray' }, { value: 'dvd', label: 'DVD' }, { value: 'more', label: 'Más' }]} />
        ) : null}
        {open && tab === 'mp4' ? <Mp4Panel key="mp4" project={project} onClose={close} setBusy={setBusy} /> : null}
        {open && tab === 'bluray' ? <DiscPanel key="bd" kind="bluray" project={project} onClose={close} setBusy={setBusy} setWide={setWide} /> : null}
        {open && tab === 'dvd' ? <DiscPanel key="dvd" kind="dvd" project={project} onClose={close} setBusy={setBusy} setWide={setWide} /> : null}
        {open && tab === 'more' ? <ExtrasPanel key="more" project={project} onClose={close} setBusy={setBusy} /> : null}
      </DialogContent>
    </Dialog>
  );
}
