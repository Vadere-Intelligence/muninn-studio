import { ArrowLeft, AudioLines, CheckCircle2, FolderOpen, Image as ImageIcon, Images, Printer, Share2, Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { loadThemes, type MenuTheme } from '@/lib/disc';
import { settingsFor, DEFAULT_CUSTOM } from '@/lib/exportProfiles';
import { clock } from '@/lib/format';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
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

function NumberInput({ value, onChange, min, max, step = 1, label, suffix }: { value: number; onChange: (n: number) => void; min: number; max: number; step?: number; label: string; suffix?: string }): React.JSX.Element {
  return (
    <div className="flex items-center gap-2">
      <Input type="number" aria-label={label} className="w-24" min={min} max={max} step={step} value={Number.isFinite(value) ? value : ''} onChange={(e) => onChange(Math.min(max, Math.max(min, Number(e.target.value))))} />
      {suffix ? <span className="text-sm text-muted-foreground">{suffix}</span> : null}
    </div>
  );
}

export function ExtrasPanel({ project, onClose, setBusy }: { project: Project; onClose: () => void; setBusy: (b: boolean) => void }): React.JSX.Element {
  const [view, setView] = useState<View>('home');
  const [phase, setPhase] = useState<Phase>({ name: 'idle' });
  const call = useRef<{ cancel: () => void } | null>(null);
  const total = filmSeconds(project);
  const name = project.name || 'Mi película';
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);

  // settings of each tool
  const [gifStart, setGifStart] = useState(0);
  const [gifLength, setGifLength] = useState(Math.min(8, Math.max(2, Math.floor(total))));
  const [gifWidth, setGifWidth] = useState<'320' | '480' | '720'>('480');
  const [perSecond, setPerSecond] = useState(1);
  const [pictureFormat, setPictureFormat] = useState<'jpg' | 'png'>('jpg');
  const [audioFormat, setAudioFormat] = useState<'mp3' | 'flac' | 'm4a' | 'wav'>('mp3');
  const [at, setAt] = useState(Math.min(10, total / 2));
  const [stillFormat, setStillFormat] = useState<'jpg' | 'png'>('jpg');
  const [kind, setKind] = useState<'bd' | 'dvd'>('bd');
  const [what, setWhat] = useState<'both' | 'label' | 'cover'>('both');
  const [bleed, setBleed] = useState(false);
  const [themes, setThemes] = useState<MenuTheme[]>([]);
  const [template, setTemplate] = useState('cine');
  useEffect(() => {
    if (view === 'print') {
      void loadThemes(() => rpc<{ themes: MenuTheme[] }>('disc.themes', {}).promise).then(setThemes);
    }
  }, [view]);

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
        setPhase({ name: 'error', message: errorMessage(e) });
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
    const out = await window.muninn.pickSavePath(`${name}`, 'gif', 'GIF animado');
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
    const out = await window.muninn.pickSavePath(name, audioFormat, 'Audio');
    if (!out) {
      return;
    }
    await run('Sacando el sonido…', async (progress) => {
      const r = await tracked<{ path: string }>('export.extra', { kind: 'audio', project, out, format: audioFormat }, progress);
      return { path: r.path };
    });
  };
  const frame = async (): Promise<void> => {
    const out = await window.muninn.pickSavePath(`${name} (foto)`, stillFormat, 'Foto');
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
      <div className="space-y-5">
        <p className="font-medium" aria-live="polite">
          {phase.label}
        </p>
        <Progress value={phase.fraction} label="Progreso" />
        <div className="flex justify-end">
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            Cancelar
          </Button>
        </div>
      </div>
    );
  }
  if (phase.name === 'done') {
    return (
      <div className="space-y-6">
        <h3 className="font-display text-xl font-semibold tracking-tight">Ya está</h3>
        <div className="flex items-start gap-3">
          <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
          <div className="min-w-0">
            <p className="break-all text-sm select-text">{phase.path}</p>
            {phase.note ? <p className="mt-1 text-sm text-accent-text">{phase.note}</p> : null}
            <p className="text-sm text-muted-foreground">Ha tardado {clock(phase.seconds)}.</p>
          </div>
        </div>
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={() => { setPhase({ name: 'idle' }); setView('home'); }}>
            Hacer otra cosa
          </Button>
          <Button variant="ghost" onClick={onClose}>
            Cerrar
          </Button>
          <Button variant="primary" onClick={() => window.muninn.showInFolder(phase.path)}>
            <FolderOpen /> Abrir carpeta
          </Button>
        </div>
      </div>
    );
  }
  if (phase.name === 'error') {
    return (
      <div className="space-y-6">
        <p className="text-sm text-destructive select-text">No ha podido crearse. {phase.message}</p>
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={onClose}>
            Cerrar
          </Button>
          <Button variant="secondary" onClick={() => setPhase({ name: 'idle' })}>
            Volver a intentarlo
          </Button>
        </div>
      </div>
    );
  }

  if (view === 'home') {
    return (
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
      </div>
    );
  }

  const card = CARDS.find((c) => c.view === view)!;
  const go = view === 'youtube' ? youtube : view === 'gif' ? gif : view === 'frames' ? frames : view === 'audio' ? audio : view === 'frame' ? frame : print;
  return (
    <div className="space-y-5">
      <div className="flex items-center gap-2">
        <Button variant="ghost" size="icon" aria-label="Volver" onClick={() => setView('home')}>
          <ArrowLeft />
        </Button>
        <div>
          <h3 className="font-display text-lg font-semibold tracking-tight">{card.title}</h3>
          <p className="text-xs text-muted-foreground">{card.hint}</p>
        </div>
      </div>

      {view === 'youtube' ? <p className="text-sm text-muted-foreground">Se guarda un vídeo 4K y se abre la página de YouTube. No hace falta dar ninguna clave aquí: lo subes tú, con tu cuenta.</p> : null}

      {view === 'gif' ? (
        <>
          <Row label="Desde el segundo">
            <NumberInput label="Desde el segundo" value={gifStart} min={0} max={Math.max(0, total - 1)} onChange={setGifStart} suffix={`de ${Math.round(total)} s`} />
          </Row>
          <Row label="Cuánto dura" hint="Hasta 20 segundos: más largo pesa demasiado.">
            <NumberInput label="Segundos de GIF" value={gifLength} min={1} max={20} onChange={setGifLength} suffix="segundos" />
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
                <button key={t.id} type="button" role="radio" aria-checked={t.id === template} onClick={() => setTemplate(t.id)} className={cn('flex h-9 items-center gap-2 rounded-lg px-2.5 text-sm transition-colors', t.id === template ? 'bg-raised shadow-[0_0_0_1.5px_var(--accent)]' : 'hover:bg-raised/60')}>
                  <span className="size-4 rounded-full" style={{ background: `linear-gradient(135deg, ${t.colors.top}, ${t.colors.accent})` }} />
                  {t.name}
                </button>
              ))}
            </div>
          </Row>
          {what !== 'label' ? (
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={bleed} onChange={(e) => setBleed(e.target.checked)} className="size-4 accent-[var(--accent)]" />
              Añadir 3 mm de margen para el corte
            </label>
          ) : null}
        </>
      ) : null}

      <div className="flex justify-end gap-2">
        <Button variant="ghost" onClick={() => setView('home')}>
          Atrás
        </Button>
        <Button variant="primary" onClick={() => void go()}>
          {view === 'frames' ? 'Elegir carpeta' : view === 'print' ? 'Elegir dónde guardar' : 'Elegir dónde guardar'}
        </Button>
      </div>
    </div>
  );
}
