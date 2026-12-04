import { AudioLines, CheckCircle2, FolderOpen, Image as ImageIcon, Images, Printer, Share2, Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Slider as RadixSlider } from 'radix-ui';
import { toast } from 'sonner';
import { folderOf, PanelShell } from '@/components/ExportShell';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { fileName, loadThemes, type MenuTheme } from '@/lib/disc';
import { settingsFor, DEFAULT_CUSTOM } from '@/lib/exportProfiles';
import { clock } from '@/lib/format';
import { useJobs } from '@/lib/jobs';
import { friendlyError } from '@/lib/errors';
import { errorMessage, fileUrl, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project } from '@/lib/types';
import { cn } from '@/lib/utils';

type View = 'home' | 'youtube' | 'gif' | 'frames' | 'audio' | 'frame' | 'print';
type Phase = { name: 'idle' } | { name: 'running'; label: string; fraction: number } | { name: 'done'; path: string; note?: string; seconds: number } | { name: 'error'; message: string };

export const YOUTUBE_UPLOAD_URL = 'https://www.youtube.com/upload';

/** Seconds the film lasts, from its clips (a transition overlaps its neighbours, so this is a little long: only used to bound sliders). */
export function filmSeconds(project: Project): number {
  const film = project.films[0];
  if (!film) {
    return 0;
  }
  const total = film.tracks.visual.reduce((s, c) => s + c.duration, 0);
  const overlap = film.tracks.visual.reduce((s, c) => s + (c.transition?.duration ?? 0), 0);
  return Math.max(1, Math.round((total - overlap) * 10) / 10);
}

const CARDS: { view: Exclude<View, 'home'>; icon: React.ReactNode; title: string; hint: string }[] = [
  { view: 'youtube', icon: <Share2 />, title: 'Subir a YouTube', hint: 'Prepara el vídeo con el volumen de YouTube y abre su página de subida.' },
  { view: 'gif', icon: <Sparkles />, title: 'GIF animado', hint: 'Un trocito corto de la película, para mandar por el móvil.' },
  { view: 'frame', icon: <ImageIcon />, title: 'Foto de un momento', hint: 'Guarda como foto lo que se ve en un instante de la película.' },
  { view: 'frames', icon: <Images />, title: 'Secuencia de imágenes', hint: 'Una carpeta con fotogramas numerados, para editar en otro programa.' },
  { view: 'audio', icon: <AudioLines />, title: 'Solo el sonido', hint: 'La música y el sonido de la película en MP3, FLAC, M4A o WAV.' },
  { view: 'print', icon: <Printer />, title: 'Etiqueta y carátula', hint: 'Para imprimir: etiqueta redonda del disco y carátula de la caja.' },
];

function Row({ label, children, hint }: { label: string; children: React.ReactNode; hint?: string }): React.JSX.Element {
  return (
    <div className="space-y-1.5">
      <div className="text-sm font-medium">{label}</div>
      {children}
      {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
    </div>
  );
}

/** A bar with two handles: the piece of the film a GIF is cut from (at most `maxLength` seconds long). */
function RangeStrip({ total, start, length, maxLength, onChange }: { total: number; start: number; length: number; maxLength: number; onChange: (start: number, length: number) => void }): React.JSX.Element {
  const end = Math.min(total, start + length);
  return (
    <div className="space-y-1">
      <RadixSlider.Root
        value={[start, end]}
        min={0}
        max={Math.max(1, total)}
        step={0.5}
        minStepsBetweenThumbs={2}
        onValueChange={(v) => {
          let [a = 0, b = 1] = v;
          if (b - a > maxLength) {
            // The handle that was not moved gives way: the piece never gets longer than the maximum.
            if (a !== start) {
              b = a + maxLength;
            } else {
              a = b - maxLength;
            }
          }
          onChange(Math.max(0, a), Math.max(1, b - a));
        }}
        className="relative flex h-10 w-full touch-none items-center select-none"
      >
        <RadixSlider.Track className="relative h-3 grow overflow-hidden rounded-md bg-raised">
          <RadixSlider.Range className="absolute h-full bg-accent/70" />
        </RadixSlider.Track>
        <RadixSlider.Thumb aria-label="Principio del trozo" className="block h-6 w-3 rounded-md border-2 border-accent bg-background shadow focus-visible:ring-2 focus-visible:ring-accent" />
        <RadixSlider.Thumb aria-label="Final del trozo" className="block h-6 w-3 rounded-md border-2 border-accent bg-background shadow focus-visible:ring-2 focus-visible:ring-accent" />
      </RadixSlider.Root>
      <p className="text-xs text-muted-foreground tabular">
        Desde {clock(start)} hasta {clock(end)} · dura {Math.round((end - start) * 10) / 10} s
      </p>
    </div>
  );
}

function NumberInput({ value, onChange, min, max, step = 1, label, suffix }: { value: number; onChange: (n: number) => void; min: number; max: number; step?: number; label: string; suffix?: string }): React.JSX.Element {
  return (
    <div className="flex items-center gap-2">
      <Input type="number" aria-label={label} className="w-24" min={min} max={max} step={step} value={Number.isFinite(value) ? value : ''} onChange={(e) => onChange(Math.min(max, Math.max(min, Number(e.target.value))))} />
      {suffix ? <span className="text-sm text-muted-foreground">{suffix}</span> : null}
    </div>
  );
}

export function ExtrasPanel({ project, onClose, setBusy, playhead = 0 }: { project: Project; onClose: () => void; setBusy: (b: boolean) => void; /** Where the editor's playhead is, in seconds: the GIF and the photo start there. */ playhead?: number }): React.JSX.Element {
  const jobs = useJobs();
  const [view, setView] = useState<View>('home');
  const [phase, setPhase] = useState<Phase>({ name: 'idle' });
  const call = useRef<{ cancel: () => void } | null>(null);
  const total = filmSeconds(project);
  const name = project.name || 'Mi película';
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  useEffect(() => () => call.current?.cancel(), []);

  // settings of each tool
  const startAt = Math.min(Math.max(0, Math.round(playhead * 2) / 2), Math.max(0, total - 2));
  const [gifStart, setGifStart] = useState(startAt);
  const [gifLength, setGifLength] = useState(Math.min(8, Math.max(2, Math.floor(total - startAt))));
  const [gifWidth, setGifWidth] = useState<'320' | '480' | '720'>('480');
  const [perSecond, setPerSecond] = useState(1);
  const [pictureFormat, setPictureFormat] = useState<'jpg' | 'png'>('jpg');
  const [audioFormat, setAudioFormat] = useState<'mp3' | 'flac' | 'm4a' | 'wav'>('mp3');
  const [at, setAt] = useState(Math.min(Math.max(0, playhead), Math.max(1, total)));
  const [stillFormat, setStillFormat] = useState<'jpg' | 'png'>('jpg');
  const [kind, setKind] = useState<'bd' | 'dvd'>('bd');
  const [what, setWhat] = useState<'both' | 'label' | 'cover'>('both');
  const [bleed, setBleed] = useState(false);
  const [themes, setThemes] = useState<MenuTheme[]>([]);
  const [template, setTemplate] = useState('cine');
  const [artwork, setArtwork] = useState<{ label?: string; cover?: string } | null>(null);
  useEffect(() => {
    if (view === 'print') {
      void loadThemes(() => rpc<{ themes: MenuTheme[] }>('disc.themes', {}).promise).then(setThemes);
    }
  }, [view]);

  // A small picture of what would be printed, redrawn when a choice changes (the server draws the same artwork it will print).
  useEffect(() => {
    if (view !== 'print') {
      return;
    }
    let alive = true;
    const timer = window.setTimeout(() => {
      void (async () => {
        try {
          const info = await window.muninn.appInfo();
          const outDir = `${info.cache}/artwork-preview/${what}-${kind}-${template}-${bleed ? 'b' : 'n'}`;
          const r = await rpc<{ files: string[] }>('disc.artwork', { project, outDir, what, template, case: kind, bleed, preview: true }).promise;
          if (alive) {
            setArtwork({ label: r.files.find((f) => f.endsWith('-etiqueta.png')), cover: r.files.find((f) => f.endsWith('-caratula.png')) });
          }
        } catch {
          if (alive) {
            setArtwork(null);
          }
        }
      })();
    }, 350);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
    // The project only matters when the dialog opens: the picture does not follow every edit.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [view, what, kind, template, bleed]);

  const run = async (label: string, work: (progress: (p: ProgressEvent) => void) => Promise<{ path: string; note?: string }>): Promise<void> => {
    const started = Date.now();
    setPhase({ name: 'running', label, fraction: 0.02 });
    try {
      const r = await work((p) => setPhase({ name: 'running', label, fraction: p.stage === 'rendering' && p.total > 0 ? 0.05 + 0.9 * (p.done / p.total) : 0.03 }));
      setPhase({ name: 'done', path: r.path, note: r.note, seconds: (Date.now() - started) / 1000 });
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'idle' });
        toast('Cancelado');
      } else {
        setPhase({ name: 'error', message: friendlyError(e) });
      }
    }
  };
  const tracked = <T,>(method: Parameters<typeof rpc>[0], params: unknown, onProgress: (p: ProgressEvent) => void): Promise<T> => {
    const handle = rpc<T>(method, params, onProgress);
    call.current = handle;
    return handle.promise;
  };

  const youtube = async (): Promise<void> => {
    const out = await window.muninn.pickExportPath(`${name} (YouTube)`);
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const s = settingsFor('youtube', DEFAULT_CUSTOM);
    await run('Preparando el vídeo para YouTube…', async (progress) => {
      const r = await tracked<{ videoPath: string }>('render.start', { project, out, resolution: s.resolution, hw: info.hw, codec: s.codec, crf: s.crf, fps: s.fps, loudness: s.loudness }, progress);
      window.muninn.openExternal(YOUTUBE_UPLOAD_URL);
      return { path: r.videoPath, note: 'Se ha abierto la página de YouTube en tu navegador: arrastra allí el vídeo para subirlo.' };
    });
  };
  const gif = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(`${name}`, 'gif', 'GIF animado');
    if (!out) {
      return;
    }
    await run('Creando el GIF…', async (progress) => {
      const r = await tracked<{ path: string; bytes: number }>('export.extra', { kind: 'gif', project, out, start: gifStart, seconds: gifLength, width: Number(gifWidth), fps: 12 }, progress);
      return { path: r.path, note: `Pesa ${(r.bytes / 1_000_000).toFixed(1)} MB.` };
    });
  };
  const frames = async (): Promise<void> => {
    const parent = await window.muninn.pickOutputFolder();
    if (!parent) {
      return;
    }
    const out = `${parent}/${name.replace(/[\\/:*?"<>|]+/g, ' ').trim()} (imágenes)`;
    await run('Sacando los fotogramas…', async (progress) => {
      const r = await tracked<{ path: string; files: number }>('export.extra', { kind: 'frames', project, out, perSecond, format: pictureFormat }, progress);
      return { path: r.path, note: `${r.files} imágenes.` };
    });
  };
  const audio = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(name, audioFormat, 'Audio');
    if (!out) {
      return;
    }
    await run('Sacando el sonido…', async (progress) => {
      const r = await tracked<{ path: string }>('export.extra', { kind: 'audio', project, out, format: audioFormat }, progress);
      return { path: r.path };
    });
  };
  const frame = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(`${name} (foto)`, stillFormat, 'Foto');
    if (!out) {
      return;
    }
    await run('Dibujando la foto…', async () => {
      const r = await tracked<{ path: string }>('export.frame', { project, at, out }, () => undefined);
      return { path: r.path };
    });
  };
  const print = async (): Promise<void> => {
    const outDir = await window.muninn.pickOutputFolder();
    if (!outDir) {
      return;
    }
    await run('Preparando la etiqueta y la carátula…', async () => {
      const r = await tracked<{ files: string[] }>('disc.artwork', { project, outDir, what, template, case: kind, bleed }, () => undefined);
      return { path: r.files[0] ?? outDir, note: 'Los PDF están a tamaño real: imprímelos al 100 %.' };
    });
  };

  if (phase.name === 'running') {
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            Cancelar
          </Button>
        }
      >
        <div className="space-y-5">
          <p className="font-medium" aria-live="polite">
            {phase.label}
          </p>
          <Progress value={phase.fraction} label="Progreso" />
        </div>
      </PanelShell>
    );
  }
  if (phase.name === 'done') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={() => { setPhase({ name: 'idle' }); setView('home'); }}>
              Hacer otra cosa
            </Button>
            <Button variant="ghost" onClick={onClose}>
              Cerrar
            </Button>
            <Button variant="primary" onClick={() => window.muninn.showInFolder(phase.path)}>
              <FolderOpen /> Abrir carpeta
            </Button>
          </>
        }
      >
        <div className="space-y-6">
          <h3 className="font-display text-xl font-semibold tracking-tight">Ya está</h3>
          <div className="flex items-start gap-3">
            <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
            <div className="min-w-0">
              <p className="break-words text-sm select-text" title={phase.path}>
                {fileName(phase.path)}
                {folderOf(phase.path) ? ` · en ${folderOf(phase.path)}` : ''}
              </p>
              {phase.note ? <p className="mt-1 text-sm text-accent-text">{phase.note}</p> : null}
              <p className="text-sm text-muted-foreground">Ha tardado {clock(phase.seconds)}.</p>
            </div>
          </div>
        </div>
      </PanelShell>
    );
  }
  if (phase.name === 'error') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={onClose}>
              Cerrar
            </Button>
            <Button variant="secondary" onClick={() => setPhase({ name: 'idle' })}>
              Volver a intentarlo
            </Button>
          </>
        }
      >
        <p className="text-sm text-destructive select-text">No ha podido crearse. {phase.message}</p>
      </PanelShell>
    );
  }

  if (view === 'home') {
    return (
      <PanelShell>
      <div className="grid gap-2 sm:grid-cols-2" role="list">
        {CARDS.map((c) => (
          <button key={c.view} type="button" role="listitem" onClick={() => setView(c.view)} className="flex items-start gap-3 rounded-xl border border-border p-3.5 text-left transition-colors hover:bg-raised">
            <span className="mt-0.5 grid size-9 shrink-0 place-items-center rounded-lg bg-raised text-accent-text [&_svg]:size-4.5">{c.icon}</span>
            <span className="min-w-0">
              <span className="block text-sm font-medium">{c.title}</span>
              <span className="block text-xs text-muted-foreground">{c.hint}</span>
            </span>
          </button>
        ))}
        <button type="button" role="listitem" onClick={() => { onClose(); jobs.setCleanOpen(true); }} className="flex items-start gap-3 rounded-xl border border-border p-3.5 text-left transition-colors hover:bg-raised" data-testid="open-clean">
          <span className="mt-0.5 grid size-9 shrink-0 place-items-center rounded-lg bg-raised text-accent-text [&_svg]:size-4.5">
            <Sparkles />
          </span>
          <span className="min-w-0">
            <span className="block text-sm font-medium">Limpiar un archivo</span>
            <span className="block text-xs text-muted-foreground">Quita ruido, estabiliza o iguala el volumen de un audio o un vídeo, sin tocar la película.</span>
          </span>
        </button>
      </div>
      </PanelShell>
    );
  }

  const card = CARDS.find((c) => c.view === view)!;
  const go = view === 'youtube' ? youtube : view === 'gif' ? gif : view === 'frames' ? frames : view === 'audio' ? audio : view === 'frame' ? frame : print;
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={() => setView('home')}>
            Atrás
          </Button>
          <Button variant="primary" onClick={() => void go()}>
            {view === 'frames' ? 'Elegir carpeta' : 'Elegir dónde guardar'}
          </Button>
        </>
      }
    >
    <div className="space-y-5">
      <div>
        <h3 className="font-display text-lg font-semibold tracking-tight">{card.title}</h3>
        <p className="text-xs text-muted-foreground">{card.hint}</p>
      </div>

      {view === 'youtube' ? <p className="text-sm text-muted-foreground">Se guarda un vídeo 4K y se abre la página de YouTube. No hace falta dar ninguna clave aquí: lo subes tú, con tu cuenta.</p> : null}

      {view === 'gif' ? (
        <>
          <Row label="Qué trozo" hint="Arrastra los extremos. Hasta 20 segundos: más largo pesa demasiado.">
            <RangeStrip total={total} start={gifStart} length={gifLength} maxLength={20} onChange={(a, len) => { setGifStart(a); setGifLength(len); }} />
          </Row>
          <Row label="Tamaño">
            <Segmented label="Tamaño del GIF" value={gifWidth} onChange={setGifWidth} options={[{ value: '320', label: 'Pequeño' }, { value: '480', label: 'Normal' }, { value: '720', label: 'Grande' }]} />
          </Row>
        </>
      ) : null}

      {view === 'frames' ? (
        <>
          <Row label="Cuántas por segundo" hint="Con 1 sale una imagen cada segundo; con 25, todas.">
            <NumberInput label="Imágenes por segundo" value={perSecond} min={0.1} max={25} step={0.5} onChange={setPerSecond} suffix="por segundo" />
          </Row>
          <Row label="Formato">
            <Segmented label="Formato de las imágenes" value={pictureFormat} onChange={setPictureFormat} options={[{ value: 'jpg', label: 'JPEG (ligero)' }, { value: 'png', label: 'PNG (sin pérdida)' }]} />
          </Row>
        </>
      ) : null}

      {view === 'audio' ? (
        <Row label="Formato">
          <Segmented label="Formato del sonido" value={audioFormat} onChange={setAudioFormat} options={[{ value: 'mp3', label: 'MP3' }, { value: 'm4a', label: 'M4A' }, { value: 'flac', label: 'FLAC' }, { value: 'wav', label: 'WAV' }]} />
        </Row>
      ) : null}

      {view === 'frame' ? (
        <>
          <Row label={`En el segundo ${Math.round(at * 10) / 10}`}>
            <Slider value={[at]} min={0} max={Math.max(1, total)} step={0.1} onValueChange={(v) => setAt(v[0] ?? 0)} aria-label="Momento de la película" />
          </Row>
          <Row label="Formato">
            <Segmented label="Formato de la foto" value={stillFormat} onChange={setStillFormat} options={[{ value: 'jpg', label: 'JPEG' }, { value: 'png', label: 'PNG' }]} />
          </Row>
        </>
      ) : null}

      {view === 'print' ? (
        <>
          <div className="flex min-h-[148px] items-center justify-center gap-4 rounded-xl bg-raised p-3" data-testid="artwork-preview" aria-label="Vista previa de lo que se imprimirá">
            {artwork?.label && what !== 'cover' ? <img src={fileUrl(artwork.label)} alt="Etiqueta del disco" className="size-32 rounded-full object-cover shadow-md" /> : null}
            {artwork?.cover && what !== 'label' ? <img src={fileUrl(artwork.cover)} alt="Carátula de la caja" className="max-h-32 max-w-[70%] rounded-md object-contain shadow-md" /> : null}
            {!artwork ? <span className="text-sm text-muted-foreground">Dibujando la vista previa…</span> : null}
          </div>
          <Row label="Qué quieres imprimir">
            <Segmented label="Qué imprimir" value={what} onChange={setWhat} options={[{ value: 'both', label: 'Las dos cosas' }, { value: 'label', label: 'Etiqueta' }, { value: 'cover', label: 'Carátula' }]} />
          </Row>
          {what !== 'label' ? (
            <Row label="Tipo de caja">
              <Segmented label="Tipo de caja" value={kind} onChange={setKind} options={[{ value: 'bd', label: 'Blu-ray' }, { value: 'dvd', label: 'DVD' }]} />
            </Row>
          ) : null}
          <Row label="Colores y letra" hint="Los de la plantilla del menú.">
            <div className="flex flex-wrap gap-1.5" role="radiogroup" aria-label="Plantilla de colores">
              {themes.map((t) => (
                <button key={t.id} type="button" role="radio" aria-checked={t.id === template} onClick={() => setTemplate(t.id)} className={cn('flex h-10 items-center gap-2 rounded-lg px-3 text-sm transition-colors', t.id === template ? 'bg-raised shadow-[0_0_0_1.5px_var(--accent)]' : 'hover:bg-raised/60')}>
                  <span className="size-4 rounded-full" style={{ background: `linear-gradient(135deg, ${t.colors.top}, ${t.colors.accent})` }} />
                  {t.name}
                </button>
              ))}
            </div>
          </Row>
          {what !== 'label' ? (
            <label className="flex h-10 items-center justify-between gap-4 text-sm">
              Añadir 3 mm de margen para el corte
              <Switch checked={bleed} onCheckedChange={setBleed} aria-label="Añadir 3 mm de margen para el corte" />
            </label>
          ) : null}
        </>
      ) : null}
    </div>
    </PanelShell>
  );
}
