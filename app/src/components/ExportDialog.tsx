import { ArrowDown, ArrowUp, CheckCircle2, Disc3, ListPlus, Plus, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Select } from '@/components/ui/select';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { fileSize } from '@/lib/edit';
import { timeText } from '@/lib/estimate';
import { discInput, filmInput } from '@/lib/exportEstimate';
import { useJobs, useKeepAwake } from '@/lib/jobs';
import { PowerOption } from '@/components/PowerOption';
import { sizeRangeText, useSizeRanges } from '@/lib/exportSize';
import { DEFAULT_CUSTOM, FORMATS, KEEPS_VIDEO, PROFILES, extensionOf, isVertical, settingsFor, suffixFor, type CustomChoice, type FormatId, type FpsChoice, type ProfileId, type QualityChoice, type SizeChoice } from '@/lib/exportProfiles';
import { BurnPanel } from '@/components/BurnPanel';
import { ExportFinished } from '@/components/ExportFinished';
import { elapsedText, PanelShell, remainingFromSeconds, remainingText, StepIndicator, type DialogHeader } from '@/components/ExportShell';
import { ExtrasPanel } from '@/components/ExtrasPanel';
import { MenuEditor } from '@/components/MenuEditor';
import { cleanMenu, DEFAULT_MENU, type MenuCustomization } from '@/lib/disc';
import { useThemes } from '@/lib/themes';
import { baseName, clock, songTitle } from '@/lib/format';
import { errorDetails, errorLogFile, friendlyError, isCancelledError, openErrorLog } from '@/lib/errors';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project, ProjectReply, ReframeMode } from '@/lib/types';
import { markBusy } from '@/lib/busy';
import { cn } from '@/lib/utils';

type Phase = { name: 'config' } | { name: 'running'; stage: string; done: number; total: number; fps: number; started: number; film?: number; films?: number } | { name: 'done'; path: string; seconds: number; extra?: string[] } | { name: 'error'; message: string; error?: unknown };

interface Estimate {
  films: { name: string; seconds: number; bytes: number }[];
  bytes: number;
  media: { key: string; name: string; usableBytes: number } | null;
  fits: boolean;
  reduced?: boolean;
  suggestedMedia?: { key: string; name: string; usableBytes: number } | null;
  warnings: string[];
}

interface OtherFilm {
  path: string;
  name: string;
  seconds: number;
}

const DISC_STEPS: { id: string; label: string; weight: number }[] = [
  { id: 'render', label: 'Creando el vídeo', weight: 0.35 },
  { id: 'encode', label: 'Preparándola para el disco', weight: 0.35 },
  { id: 'menus', label: 'Dibujando los menús', weight: 0.05 },
  { id: 'authoring', label: 'Montando el disco', weight: 0.15 },
  { id: 'verify', label: 'Comprobando que funciona', weight: 0.1 },
];

const SAVE_ELSEWHERE_CODES = ['cannot-write', 'name-too-long', 'disk-full'];

function Failed({ message, error, onClose, onRetry, onElsewhere }: { message: string; error?: unknown; onClose: () => void; onRetry: () => void; onElsewhere?: () => void }): React.JSX.Element {
  const details = error ? errorDetails(error) : '';
  const log = error ? errorLogFile(error) : null;
  const code = typeof error === 'object' && error !== null ? (error as { errorCode?: string }).errorCode : undefined;
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            Cerrar
          </Button>
          {onElsewhere && code && SAVE_ELSEWHERE_CODES.includes(code) ? (
            <Button variant="secondary" onClick={onElsewhere}>
              Guardar en otro sitio…
            </Button>
          ) : null}
          <Button variant="secondary" onClick={onRetry}>
            Volver a intentarlo
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        <p className="text-sm text-destructive select-text">No ha podido crearse. {message}</p>
        {details ? (
          <details className="text-xs text-muted-foreground">
            <summary className="flex h-8 cursor-pointer items-center">Ver detalles</summary>
            <pre className="max-h-40 overflow-y-auto whitespace-pre-wrap break-words rounded-lg bg-raised p-2 font-mono select-text">{details}</pre>
          </details>
        ) : null}
        {log ? (
          <Button variant="ghost" onClick={() => openErrorLog(log)}>
            Abrir el registro
          </Button>
        ) : null}
      </div>
    </PanelShell>
  );
}

// ---- MP4 ----

function Mp4Panel({ project, onClose, setBusy, setHeader, onBurn, onUseCanvas }: { project: Project; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void; onBurn: () => void; onUseCanvas?: (aspect: string, reframe: ReframeMode) => Promise<void> }): React.JSX.Element {
  const [profile, setProfile] = useState<ProfileId>('hq');
  const [custom, setCustom] = useState<CustomChoice>(DEFAULT_CUSTOM);
  const settings = settingsFor(profile, custom);
  // The film is cut for the shape of the export: a vertical export of a wide film follows the people, the centre, or keeps the bars.
  const [reframe, setReframe] = useState<ReframeMode>(project.reframe ?? 'smart');
  const shapeChanges = isVertical(settings.resolution) !== project.output.height > project.output.width;
  const reframeBlock = useRef<HTMLDivElement>(null);
  // The list of profiles scrolls: bring the choice into view when it appears.
  useEffect(() => {
    if (shapeChanges) {
      reframeBlock.current?.scrollIntoView({ block: 'nearest' });
    }
  }, [shapeChanges]);
  // The size every choice would give, under its name; «Personalizado» follows the settings live.
  const allSettings = React.useMemo(() => Object.fromEntries(PROFILES.map((p) => [p.id, settingsFor(p.id, custom)])), [custom]);
  const sizes = useSizeRanges(project, allSettings);
  const jobs = useJobs();
  const [hardware, setHardware] = useState(false);
  useEffect(() => {
    void window.muninn.appInfo().then((info) => setHardware(info.hw !== null));
  }, []);
  const timeOf = (id: ProfileId): string | null => {
    const seconds = sizes[id]?.seconds;
    return seconds && seconds > 0 ? timeText(jobs.estimate(filmInput(project, allSettings[id]!, seconds, hardware))) : null;
  };
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [unavailable, setUnavailable] = useState<string[]>([]);
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  // Leaving while it runs (the editor closes) stops the work on the server instead of leaving it running unseen.
  useEffect(() => () => call.current?.cancel(), []);
  useEffect(() => {
    setHeader(phase.name === 'done' ? { title: 'Tu película está lista', hideTabs: true } : null);
  }, [phase.name, setHeader]);
  useEffect(() => () => setHeader(null), [setHeader]);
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

  const renderParams = (out: string, hw: 'auto' | null): Record<string, unknown> => ({ project, out, resolution: settings.resolution, hw, codec: settings.codec, crf: settings.crf, fps: settings.fps, loudness: settings.loudness, format: settings.format, hdr: settings.hdr === true, reframe: shapeChanges ? reframe : undefined, smoothFps: settings.smoothFps === true });

  /** Puts the export in the queue with the settings as they are now; the film can be edited meanwhile. */
  const enqueue = async (): Promise<void> => {
    if (limits && !limits.ok) {
      toast.error('Este equipo no puede hacer esta exportación', { description: limits.problems.join(' ') });
      return;
    }
    const out = await window.muninn.pickExportPath((project.name || 'Mi película') + suffixFor(profile), extensionOf(settings.format));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const seconds = sizes[profile]?.seconds ?? 0;
    jobs.enqueue({ kind: 'film', title: PROFILES.find((p) => p.id === profile)?.title ?? 'Película', detail: `${project.name || 'Mi película'} · ${baseName(out)}`, method: 'render.start', params: renderParams(out, info.hw), allow: [out], input: filmInput(project, settings, seconds, info.hw !== null) });
    toast.success('Añadido a la cola', { action: { label: 'Ver la cola', onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (limits && !limits.ok) {
      toast.error('Este equipo no puede hacer esta exportación', { description: limits.problems.join(' ') });
      return;
    }
    if (jobs.running) {
      toast('La cola está trabajando', { description: 'Añade esta exportación a la cola y se hará después.' });
      return;
    }
    const out = await window.muninn.pickExportPath((project.name || 'Mi película') + suffixFor(profile), extensionOf(settings.format));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'preparing', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ videoPath: string; seconds: number }>('render.start', renderParams(out, info.hw), (p: ProgressEvent) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      const took = (Date.now() - started) / 1000;
      jobs.record(filmInput(project, settings, r.seconds, info.hw !== null), took);
      setPhase({ name: 'done', path: r.videoPath, seconds: took });
      jobs.afterDirect(true);
    } catch (e) {
      if (isCancelled(e) || isCancelledError(e)) {
        setPhase({ name: 'config' });
        toast('Exportación cancelada');
      } else {
        setPhase({ name: 'error', message: friendlyError(e), error: e });
      }
    }
  };

  if (phase.name === 'running') {
    const fraction = phase.stage === 'rendering' && phase.total > 0 ? 0.1 + 0.88 * (phase.done / phase.total) : phase.stage === 'preparing' && phase.total > 0 ? 0.1 * (phase.done / phase.total) : phase.stage === 'done' ? 1 : 0.02;
    const eta = phase.stage === 'rendering' && phase.fps > 0 ? (phase.total - phase.done) / phase.fps : null;
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            Cancelar
          </Button>
        }
      >
        <div className="space-y-5">
          <div>
            <p className="font-medium" aria-live="polite">
              {phase.stage === 'rendering' ? 'Creando el vídeo…' : 'Preparando las fotos y los vídeos…'}
            </p>
            <p className="text-sm text-muted-foreground tabular">{phase.stage === 'rendering' ? `Imagen ${phase.done} de ${phase.total}` : phase.total > 0 ? `${phase.done} de ${phase.total}` : 'Un momento…'}</p>
          </div>
          <Progress value={fraction} label="Progreso de la exportación" />
          <p className="text-xs text-muted-foreground tabular">{(eta !== null ? remainingFromSeconds(eta) : remainingText((Date.now() - phase.started) / 1000, fraction)) ?? 'Calculando el tiempo que queda…'}</p>
        </div>
      </PanelShell>
    );
  }
  if (phase.name === 'done') {
    return <ExportFinished project={project} kind="film" path={phase.path} seconds={phase.seconds} onClose={onClose} onBurn={onBurn} />;
  }
  if (phase.name === 'error') {
    return <Failed message={phase.message} error={phase.error} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} onElsewhere={() => void start()} />;
  }
  const set = <K extends keyof CustomChoice>(key: K, value: CustomChoice[K]): void => setCustom((c) => ({ ...c, [key]: value }));
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            Cancelar
          </Button>
          <Button variant="secondary" onClick={() => void enqueue()}>
            <ListPlus /> Añadir a la cola
          </Button>
          <Button variant="primary" onClick={() => void start()}>
            Guardar película…
          </Button>
        </>
      }
    >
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
                {sizes[p.id] ? (
                  <span className="flex flex-wrap gap-x-2 text-xs tabular text-muted-foreground">
                    <span data-testid={`size-${p.id}`}>{sizeRangeText(sizes[p.id]!)}</span>
                    {timeOf(p.id) ? <span data-testid={`time-${p.id}`}>· {timeOf(p.id)}</span> : null}
                  </span>
                ) : null}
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
          {custom.fps !== 'same' ? (
            <label className="flex items-center justify-between gap-4" data-testid="smooth-row">
              <span>
                <span className="block text-sm font-medium">Suavizar movimiento al subir los fotogramas</span>
                <span className="block text-xs text-muted-foreground">Si el vídeo tiene menos fotogramas que el archivo (de 24 o 30 a 60), la IA calcula los que faltan en vez de repetirlos. Tarda más en exportar y necesita el modelo opcional.</span>
              </span>
              <Switch checked={custom.smooth === true} onCheckedChange={(on) => set('smooth', on)} aria-label="Suavizar movimiento al subir los fotogramas" />
            </label>
          ) : null}
          <div className="space-y-1.5">
            <div className="text-sm font-medium">Calidad</div>
            <Segmented<QualityChoice> label="Calidad" value={custom.quality} onChange={(v) => set('quality', v)} options={[{ value: 'light', label: 'Ligera' }, { value: 'good', label: 'Buena' }, { value: 'max', label: 'Máxima' }]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">Tipo de archivo</div>
            <Select<FormatId> label="Tipo de archivo" value={custom.format} onChange={(v) => set('format', v)} className="w-full" options={FORMATS.filter((f) => !unavailable.includes(f.id)).map((f) => ({ value: f.id, label: `${f.label} (.${f.extension})` }))} />
            <p className="text-xs text-muted-foreground">{FORMATS.find((f) => f.id === custom.format)?.hint}</p>
          </div>
          {KEEPS_VIDEO.includes(custom.format) ? (
            <div className="space-y-1.5">
              <div className="text-sm font-medium">Formato de vídeo</div>
              <Segmented<'h264' | 'hevc'> label="Formato de vídeo" value={custom.codec} onChange={(v) => set('codec', v)} options={[{ value: 'h264', label: 'El más compatible' }, { value: 'hevc', label: 'Más pequeño' }]} />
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
      {shapeChanges ? (
        <div ref={reframeBlock} className="space-y-2" data-testid="export-reframe">
          <p className="text-sm font-medium">Lo que no tiene esta forma</p>
          <Segmented<ReframeMode>
            label="Qué hacer con lo que no cabe"
            className="w-full [&>button]:flex-1 [&>button]:px-1 [&>button]:text-xs"
            value={reframe}
            onChange={setReframe}
            options={[
              { value: 'smart', label: 'Recorte inteligente' },
              { value: 'centre', label: 'Centro' },
              { value: 'bands', label: 'Con bandas' },
            ]}
          />
          <p className="text-xs text-muted-foreground">
            {reframe === 'smart' ? 'El recorte sigue a las personas y lo importante, con un movimiento suave.' : reframe === 'centre' ? 'Se recorta siempre por el centro.' : 'Se ve entero sobre un fondo borroso, y el zoom de las fotos sigue a las caras.'}
          </p>
          {onUseCanvas ? (
            <Button
              variant="ghost"
              data-testid="export-preview-shape"
              onClick={() => {
                const t = toast.loading('Preparando la vista previa…');
                onUseCanvas(isVertical(settings.resolution) ? '9:16' : '16:9', reframe)
                  .then(() => toast.success('La vista previa ya tiene esta forma', { id: t, description: 'Puedes deshacerlo en el editor.' }))
                  .catch((e: unknown) => toast.error('No se ha podido cambiar la vista previa', { id: t, description: friendlyError(e) }));
              }}
            >
              Ver cómo queda en la vista previa
            </Button>
          ) : null}
        </div>
      ) : null}
      <PowerOption className="border-t border-border pt-4" />
    </div>
    </PanelShell>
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

/** Song file -> the title the film's own lane shows (never the file name). */
function songTitlesOf(project: Project): Record<string, string> {
  const titles: Record<string, string> = {};
  for (const song of project.films.flatMap((f) => f.tracks.audio.flatMap((t) => t.songs))) {
    titles[song.file] = song.title?.trim() || songTitle(song.file);
  }
  return titles;
}

/** What a disc size is called to a person: not «BD-25» but the disc they buy. */
function mediaName(media: { key: string; name: string }): string {
  const names: Record<string, string> = { bd25: 'un Blu-ray normal (25 GB)', bd50: 'un Blu-ray de doble capa (50 GB)', bd66: 'un Blu-ray de 66 GB', bd100: 'un Blu-ray de 100 GB', dvd5: 'un DVD normal', dvd9: 'un DVD de doble capa' };
  return names[media.key] ?? media.name;
}

function songsOf(project: Project): string[] {
  return [...new Set(project.films.flatMap((f) => f.tracks.audio.flatMap((t) => t.songs.map((s) => s.file))))];
}

function DiscPanel({ kind, project, onClose, setBusy, setHeader }: { kind: DiscKind; project: Project; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void }): React.JSX.Element {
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
  // Leaving while it runs (the editor closes) stops the work on the server instead of leaving it running unseen.
  useEffect(() => () => call.current?.cancel(), []);
  const hasMenu = format !== 'avchd';
  // Which of the steps «Disco · Menú · Crear · Grabar» the screen is, for the dialog's title and indicator.
  useEffect(() => {
    const burnScreen = existingIso !== null || (phase.name === 'done' && burning);
    if (burnScreen) {
      setHeader({ title: 'Grabar en disco', step: 4, noMenu: !hasMenu });
    } else if (phase.name === 'running') {
      setHeader({ title: 'Creando el disco', step: 3, noMenu: !hasMenu });
    } else if (phase.name === 'done') {
      setHeader({ title: 'Tu disco está listo', step: 3, noMenu: !hasMenu });
    } else if (phase.name === 'config' && step === 'menu' && hasMenu) {
      setHeader({ title: 'Elige el menú', description: 'Así se verá al meter el disco en el reproductor.', step: 2, wide: true });
    } else {
      setHeader(null);
    }
  }, [existingIso, phase.name, burning, step, hasMenu, setHeader]);
  useEffect(() => () => setHeader(null), [setHeader]);

  const jobs = useJobs();
  const [hardware, setHardware] = useState(false);
  useEffect(() => {
    void window.muninn.appInfo().then((info) => setHardware(info.hw !== null));
  }, []);
  const filmsParam = React.useMemo(() => entries.map((e) => (e.path ? { path: e.path } : { project })), [project, entries]);
  const discSeconds = estimate ? estimate.films.reduce((n, f) => n + f.seconds, 0) : 0;
  const discTime = discSeconds > 0 ? timeText(jobs.estimate(discInput(project, format, discSeconds, hardware))) : null;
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
      toast.error('No se ha podido abrir esa película', { description: friendlyError(e) });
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

  const discParams = (out: string, hw: 'auto' | null): Record<string, unknown> => ({ films: filmsParam, out, title, format, hw, menu: hasMenu ? cleanMenu({ ...menu, animated: !!menu.animated && format === 'bd' }) : undefined });

  /** Puts the disc in the queue as it is now (project and menu are copied), so the film can be edited while it waits. */
  const enqueue = async (): Promise<void> => {
    const out = await window.muninn.pickIsoPath(title || 'Mi película');
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const names: Record<DiscFormatId, string> = { bd: 'Blu-ray', uhd: 'Blu-ray 4K', dvd: 'DVD', avchd: 'DVD en alta definición' };
    jobs.enqueue({ kind: 'disc', title: names[format], detail: `${title || 'Mi película'} · ${baseName(out)}`, method: 'disc.start', params: discParams(out, info.hw), allow: [out], input: discInput(project, format, discSeconds, info.hw !== null) });
    toast.success('Añadido a la cola', { action: { label: 'Ver la cola', onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (jobs.running) {
      toast('La cola está trabajando', { description: 'Añade el disco a la cola y se hará después.' });
      return;
    }
    const out = await window.muninn.pickIsoPath(title || 'Mi película');
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'render', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ isoPath: string; problems: string[]; warnings: string[] }>('disc.start', discParams(out, info.hw), (p: ProgressEvent & { film?: number; films?: number }) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started, film: p.film, films: p.films });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      if (r.problems.length > 0) {
        setPhase({ name: 'error', message: `El disco se ha creado, pero la comprobación ha encontrado problemas: ${r.problems.join(' · ')}` });
      } else {
        const took = (Date.now() - started) / 1000;
        jobs.record(discInput(project, format, discSeconds, info.hw !== null), took);
        setPhase({ name: 'done', path: r.isoPath, seconds: took, extra: r.warnings });
        jobs.afterDirect(true);
      }
    } catch (e) {
      if (isCancelled(e) || isCancelledError(e)) {
        setPhase({ name: 'config' });
        setStep('config');
        toast('Creación del disco cancelada');
      } else {
        setPhase({ name: 'error', message: friendlyError(e), error: e });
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
      toast.error('No se han podido crear', { description: friendlyError(e) });
    }
  };

  if (phase.name === 'running') {
    const at = Math.max(0, DISC_STEPS.findIndex((x) => x.id === phase.stage));
    const within = phase.total > 0 ? Math.min(1, phase.done / phase.total) : 0;
    const base = DISC_STEPS.slice(0, at).reduce((s, x) => s + x.weight, 0);
    const fraction = phase.stage === 'done' ? 1 : base + (DISC_STEPS[at]?.weight ?? 0) * within;
    const left = remainingText((Date.now() - phase.started) / 1000, fraction);
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            Cancelar
          </Button>
        }
      >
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
          <p className="text-xs text-muted-foreground tabular">{left ?? 'Calculando el tiempo que queda…'} Puedes dejar el ordenador trabajando.</p>
        </div>
      </PanelShell>
    );
  }
  if (existingIso) {
    return <BurnPanel iso={existingIso} onClose={onClose} onBack={() => setExistingIso(null)} setBusy={setBusy} />;
  }
  if (phase.name === 'done' && burning) {
    return <BurnPanel iso={phase.path} onClose={onClose} onBack={() => setBurning(false)} setBusy={setBusy} />;
  }
  if (phase.name === 'done') {
    return <ExportFinished project={project} kind="disc" path={phase.path} seconds={phase.seconds} extra={phase.extra} onClose={onClose} onBurn={() => setBurning(true)} onPrint={() => void printArtwork(phase.path)} />;
  }
  if (phase.name === 'error') {
    return <Failed message={phase.message} error={phase.error} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} onElsewhere={() => void start()} />;
  }

  if (step === 'menu' && hasMenu) {
    return (
      <PanelShell
        footer={
          <>
            <span className="mr-auto text-xs text-muted-foreground">{estimate && estimate.fits && estimate.media ? `Ocupará unos ${fileSize(estimate.bytes)} · cabe en ${mediaName(estimate.media)}${discTime ? ` · ${discTime}` : ''}` : ''}</span>
            <Button variant="ghost" onClick={() => setStep('config')}>
              Atrás
            </Button>
            <Button variant="secondary" disabled={!!estimate && !estimate.fits} onClick={() => void enqueue()}>
              <ListPlus /> Añadir a la cola
            </Button>
            <Button variant="primary" disabled={!!estimate && !estimate.fits} onClick={() => void start()}>
              Crear el disco
            </Button>
          </>
        }
      >
        <MenuEditor films={filmsParam} title={title} value={menu} onChange={(m) => { menuTouched.current = true; setMenu(m); }} format={format === 'bd' ? 'bd' : format === 'uhd' ? 'uhd' : 'dvd'} songs={songsOf(project)} songTitles={songTitlesOf(project)} filmNames={filmNames} />
      </PanelShell>
    );
  }

  const formats: { value: DiscFormatId; label: string }[] = kind === 'bluray' ? [{ value: 'bd', label: 'Blu-ray Full HD' }, { value: 'uhd', label: '4K Ultra HD' }] : [{ value: 'dvd', label: 'DVD con menú' }, { value: 'avchd', label: 'DVD en alta definición' }];
  const hints: Record<DiscFormatId, string> = {
    bd: 'Se ve en cualquier reproductor de Blu-ray.',
    uhd: 'Hace falta un reproductor 4K Ultra HD. Tarda bastante más en prepararse.',
    dvd: 'Se ve en cualquier reproductor de DVD, con calidad de definición estándar.',
    avchd: 'Alta definición en un DVD normal, pero solo la leen los reproductores de Blu-ray y no tiene menús: el reproductor enseña su lista.',
  };
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            Cancelar
          </Button>
          {hasMenu ? (
            <Button variant="primary" disabled={!!estimate && !estimate.fits} onClick={() => setStep('menu')}>
              Siguiente: el menú
            </Button>
          ) : (
            <>
              <Button variant="secondary" disabled={!!estimate && !estimate.fits} onClick={() => void enqueue()}>
                <ListPlus /> Añadir a la cola
              </Button>
              <Button variant="primary" disabled={!!estimate && !estimate.fits} onClick={() => void start()}>
                Crear el disco
              </Button>
            </>
          )}
        </>
      }
    >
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
                    <button type="button" aria-label={`Subir ${filmNames[i]}`} disabled={i === 0} onClick={() => move(i, -1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
                      <ArrowUp className="size-3.5" />
                    </button>
                    <button type="button" aria-label={`Bajar ${filmNames[i]}`} disabled={i === entries.length - 1} onClick={() => move(i, 1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
                      <ArrowDown className="size-3.5" />
                    </button>
                  </>
                ) : null}
                {o.key !== 'current' ? (
                  <button type="button" aria-label={`Quitar ${o.name}`} onClick={() => setEntries((prev) => prev.filter((x) => x.key !== o.key))} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-destructive">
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
        <div className={cn('rounded-lg border px-3 py-2.5 text-sm', estimate && !estimate.fits ? 'border-destructive/50' : 'border-border')} aria-live="polite">
          {estimating && !estimate ? (
            <span className="text-muted-foreground">Calculando lo que ocupará…</span>
          ) : estimate ? (
            <>
              <p>
                Ocupará unos <strong className="font-semibold tabular">{fileSize(estimate.bytes)}</strong>
                {estimate.fits && estimate.media ? <> y cabe en <strong className="font-semibold">{mediaName(estimate.media)}</strong>.</> : <>. No cabe en ningún disco.</>}
              </p>
              {discTime ? (
                <p className="mt-1 text-xs text-muted-foreground tabular" data-testid="disc-time">
                  {discTime}.
                </p>
              ) : null}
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
        <PowerOption className="border-t border-border pt-4" />
        {kind === 'bluray' ? (
          <Button variant="ghost" onClick={() => void window.muninn.pickIsoFile().then((p) => p && setExistingIso(p))}>
            <Disc3 /> Grabar un disco que ya creaste antes
          </Button>
        ) : null}
      </div>
    </PanelShell>
  );
}

const TABS: { value: 'mp4' | 'bluray' | 'dvd' | 'more'; label: string }[] = [
  { value: 'mp4', label: 'Vídeo MP4' },
  { value: 'bluray', label: 'Blu-ray' },
  { value: 'dvd', label: 'DVD' },
  { value: 'more', label: 'Más' },
];

export function ExportDialog({ open, onOpenChange, project, playhead, onUseCanvas }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project; playhead?: number; /** Puts the film in another shape in the editor (so the preview shows it). */ onUseCanvas?: (aspect: string, reframe: ReframeMode) => Promise<void> }): React.JSX.Element {
  const [tab, setTab] = useState<'mp4' | 'bluray' | 'dvd' | 'more'>('mp4');
  const [busy, setBusy] = useState(false);
  const [header, setHeader] = useState<DialogHeader | null>(null);
  const close = (): void => onOpenChange(false);
  const wide = header?.wide === true;
  const inFlow = (header?.step ?? 1) > 1 || header?.hideTabs === true;
  useKeepAwake('export', busy);
  useEffect(() => {
    markBusy('export', busy ? 'Se está creando un vídeo o un disco' : null);
    return () => markBusy('export', null);
  }, [busy]);
  return (
    <Dialog open={open} onOpenChange={(o) => (busy ? undefined : onOpenChange(o))}>
      <DialogContent
        title={header?.title ?? 'Exportar película'}
        description={busy || header ? header?.description : 'Elige dónde quieres ver tu película.'}
        closable={!busy}
        onEscapeKeyDown={(e) => (document.activeElement?.getAttribute('role') === 'application' ? e.preventDefault() : undefined)}
        bodyClassName="flex min-h-0 flex-1 flex-col"
        className={cn('flex flex-col transition-[width] duration-200 motion-reduce:transition-none', wide ? 'h-[min(820px,calc(100vh-48px))] w-[min(1080px,calc(100vw-48px))]' : 'h-[min(640px,calc(100vh-48px))] w-[min(580px,calc(100vw-48px))]')}
      >
        {!busy && !inFlow ? <Segmented label="Formato" className="mb-6 w-full shrink-0 [&>button]:flex-1 [&>button]:px-2" value={tab} onChange={setTab} options={TABS} /> : null}
        {header?.step && header.step > 1 ? <StepIndicator step={header.step} noMenu={header.noMenu} /> : null}
        {open && tab === 'mp4' ? <Mp4Panel key="mp4" project={project} onClose={close} setBusy={setBusy} setHeader={setHeader} onBurn={() => setTab('bluray')} onUseCanvas={onUseCanvas} /> : null}
        {open && tab === 'bluray' ? <DiscPanel key="bd" kind="bluray" project={project} onClose={close} setBusy={setBusy} setHeader={setHeader} /> : null}
        {open && tab === 'dvd' ? <DiscPanel key="dvd" kind="dvd" project={project} onClose={close} setBusy={setBusy} setHeader={setHeader} /> : null}
        {open && tab === 'more' ? <ExtrasPanel key="more" project={project} onClose={close} setBusy={setBusy} playhead={playhead} /> : null}
      </DialogContent>
    </Dialog>
  );
}
