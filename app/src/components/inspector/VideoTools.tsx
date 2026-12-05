import { Camera, ChevronDown, Eraser, FlipHorizontal2, FlipVertical2, Gauge, Scissors, Snowflake, Sparkles, Vibrate, RotateCcw, RotateCw, Waves } from 'lucide-react';
import { Collapsible } from 'radix-ui';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { Section } from '@/components/inspector/parts';
import { RampEditor } from '@/components/inspector/RampEditor';
import { VideoEraseTool } from '@/components/inspector/VideoEraseEditor';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { meanSpeed, type SpeedKey } from '@/lib/clipSpeed';
import { freezeFrame, mapClip, seconds1, splitClip, type StillPhoto } from '@/lib/edit';
import { errorMessage, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Clip, VideoEdit } from '@/lib/types';
import {
  canSplitAt,
  editOf,
  isFrozen,
  looksShaky,
  RAMP_PRESETS,
  rampOf,
  rampPresetOf,
  setVideoEdit,
  soundDroppedFor,
  SPEED_STOPS,
  speedName,
  speedOf,
  tidyRamp,
  turned,
  visibleAfterSpeedChange,
} from '@/lib/video';
import { cn } from '@/lib/utils';
import { activeErases, erasesOf } from '@/lib/videoErase';

const shakeCache = new Map<string, Promise<boolean>>();

/** Does the camera shake? The analysis already says so for most clips; for the rest a quick measure (a fraction of a second) decides. */
function useShaky(clip: Clip): boolean {
  const known = clip.why?.some((w) => /\b(shaky|slight shake|stable)\b/i.test(w)) ?? false;
  const [measured, setMeasured] = useState<boolean | null>(null);
  useEffect(() => {
    setMeasured(null);
    if (known) {
      return;
    }
    let alive = true;
    const key = `${clip.source}|${clip.in ?? 0}`;
    let job = shakeCache.get(key);
    if (!job) {
      job = rpc<{ shaky: boolean }>('video.shake', { path: clip.source, in: clip.in ?? 0, seconds: 12 }).promise.then((r) => r.shaky);
      shakeCache.set(key, job);
      job.catch(() => shakeCache.delete(key));
    }
    job.then((s) => alive && setMeasured(s)).catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [clip.source, clip.in, known]);
  return known ? looksShaky(clip.why) : (measured ?? false);
}

/** One tool of the group: a row with its name and current state that opens to show its controls. */
function Tool({ icon, title, summary, active, open, onOpenChange, children }: { icon: React.ReactNode; title: string; summary: string; active: boolean; open?: boolean; onOpenChange?: (o: boolean) => void; children: React.ReactNode }): React.JSX.Element {
  return (
    <Collapsible.Root open={open} onOpenChange={onOpenChange} className="rounded-xl bg-raised/50 ring-1 ring-border/70">
      <Collapsible.Trigger className="group flex h-12 w-full items-center gap-3 rounded-xl px-3.5 text-left text-sm font-medium hover:bg-raised">
        <span className={cn('grid size-7 shrink-0 place-items-center rounded-lg [&_svg]:size-4', active ? 'bg-accent/15 text-accent-text' : 'bg-background/60 text-muted-foreground')}>{icon}</span>
        <span className="flex-1 truncate">{title}</span>
        <span className={cn('truncate text-xs', active ? 'text-accent-text' : 'text-muted-foreground')}>{summary}</span>
        <ChevronDown className="size-4 shrink-0 text-muted-foreground transition-transform group-data-[state=open]:rotate-180" />
      </Collapsible.Trigger>
      <Collapsible.Content className="space-y-4 px-3.5 pb-4 pt-1">{children}</Collapsible.Content>
    </Collapsible.Root>
  );
}

function Switchy({ label, hint, checked, onChange }: { label: string; hint?: string; checked: boolean; onChange: (on: boolean) => void }): React.JSX.Element {
  return (
    <label className="flex min-h-10 items-center justify-between gap-4">
      <span>
        <span className="block text-sm font-medium">{label}</span>
        {hint ? <span className="block text-xs text-muted-foreground">{hint}</span> : null}
      </span>
      <Switch checked={checked} onCheckedChange={onChange} aria-label={label} />
    </label>
  );
}

type SlowQuality = NonNullable<VideoEdit['slowQuality']>;

const SLOW_QUALITY_HINT: Record<SlowQuality, string> = {
  auto: 'Con la IA si la escena va por debajo de 0,75× y el modelo está instalado; si no, fusiona fotogramas.',
  blend: 'La más rápida. Con movimiento rápido se nota un poco de doble imagen.',
  flow: 'Más suave que la fusión, pero tarda varias veces más en prepararse.',
  rife: 'La más nítida y suave. Se prepara en la tarjeta gráfica; sin ella tarda mucho más. Cuanto más lenta la escena, más se nota.',
};

/** Slow-motion quality of a clip: what is used for the frames in between, how long preparing them takes and, while the AI computes them, its progress. */
function SlowQualityPicker({ clip, quality, onChange }: { clip: Clip; quality: SlowQuality; onChange: (q: SlowQuality) => void }): React.JSX.Element {
  const [model, setModel] = useState<boolean | null>(null);
  const [progress, setProgress] = useState<number | null>(null);
  useEffect(() => {
    let alive = true;
    rpc<{ rife: boolean }>('video.motion', {})
      .promise.then((r) => alive && setModel(r.rife))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);
  useEffect(() => {
    setProgress(null);
    return window.muninn.onEvent((event) => {
      if (event.method !== 'rife.progress' || event.params.clipId !== clip.id) {
        return;
      }
      const fraction = Number(event.params.fraction);
      setProgress(fraction >= 1 ? null : fraction);
    });
  }, [clip.id]);
  const needsModel = (quality === 'rife' || quality === 'auto') && model === false;
  return (
    <div className="space-y-1.5" data-testid="slow-quality">
      <div className="text-sm font-medium">Calidad de la cámara lenta</div>
      <Segmented<SlowQuality>
        label="Calidad de la cámara lenta"
        value={quality}
        onChange={onChange}
        fill
        options={[
          { value: 'auto', label: 'Automática' },
          { value: 'blend', label: 'Fusión' },
          { value: 'flow', label: 'Flujo' },
          { value: 'rife', label: 'IA' },
        ]}
      />
      <p className="text-xs text-muted-foreground">{needsModel ? 'Falta el modelo de IA (RIFE): se usa la fusión. Instálalo con tools/export-models/setup_models.sh.' : SLOW_QUALITY_HINT[quality]}</p>
      {progress !== null ? (
        <div role="progressbar" aria-label="Preparando la cámara lenta con IA" aria-valuenow={Math.round(progress * 100)} aria-valuemin={0} aria-valuemax={100} className="space-y-1" data-testid="rife-progress">
          <div className="h-1.5 overflow-hidden rounded-full bg-raised">
            <div className="h-full bg-accent transition-[width]" style={{ width: `${Math.round(progress * 100)}%` }} />
          </div>
          <p className="text-xs text-muted-foreground">Preparando la cámara lenta con IA… {Math.round(progress * 100)} %</p>
        </div>
      ) : null}
    </div>
  );
}

const STABILIZE_SUMMARY = { off: 'No', soft: 'Suave', normal: 'Normal', strong: 'Fuerte' } as const;
const DENOISE_SUMMARY = { off: 'No', light: 'Poco', strong: 'Mucho' } as const;

export interface VideoToolsProps {
  session: Session;
  clip: Clip;
  /** Seconds the clip shows on screen (without the halves of its transitions). */
  visible: number;
  /** Length of the source file (0 while unknown). */
  sourceDuration: number;
  /** Seconds after the scene begins where the playhead is; null when it is somewhere else. */
  playhead: number | null;
}

/** The "Vídeo" group of the clip inspector: speed, freeze, stabilising, turning, clean-up and cutting (zoom and framing are the "Encuadre" section next to it). */
export function VideoTools({ session, clip, visible, sourceDuration, playhead }: VideoToolsProps): React.JSX.Element {
  const { edit } = session;
  const video: VideoEdit = editOf(clip);
  const frozen = isFrozen(clip);
  const speed = speedOf(clip);
  const shaky = useShaky(clip);
  const stabilize = video.stabilize ?? 'off';
  const [busy, setBusy] = useState<'split' | 'freeze' | 'still' | null>(null);
  const [draftSpeed, setDraftSpeed] = useState<number | null>(null);
  const [stabOpen, setStabOpen] = useState(false);
  useEffect(() => {
    if (shaky && stabilize === 'off') {
      setStabOpen(true);
    }
  }, [shaky, stabilize, clip.id]);
  const shownSpeed = draftSpeed ?? speed;
  const name = speedName(shownSpeed);
  const ramp = rampOf(clip);
  const stopIndex = Math.max(0, SPEED_STOPS.findIndex((s) => Math.abs(s - shownSpeed) < 1e-6));

  const change = (patch: Partial<VideoEdit>): void => edit((p) => setVideoEdit(p, clip.id, patch), { kind: 'update' });

  const setSpeed = (next: number): void => {
    setDraftSpeed(null);
    if (Math.abs(next - speed) < 1e-6) {
      return;
    }
    const length = visibleAfterSpeedChange(visible, speed, next, sourceDuration, clip.in ?? 0);
    edit(
      // The clip's own length follows at once (the server confirms it), so a second change right after the first starts from the right numbers.
      (p) => mapClip(setVideoEdit(p, clip.id, { speed: next }), clip.id, (c) => ({ ...c, durationLocked: true, duration: c.duration - visible + length })),
      { kind: 'update', options: { durations: { [clip.id]: Math.round(length * 100) / 100 } } },
    );
  };

  const applyRamp = (keys: SpeedKey[] | null): void => {
    const tidy = keys ? tidyRamp(keys) : null;
    const next = tidy ? meanSpeed(tidy) : (video.speed ?? 1);
    // Same part of the source on screen, so the scene gets longer or shorter by the change of mean speed (never past the end of the file).
    const length = visibleAfterSpeedChange(visible, speed, next, sourceDuration, clip.in ?? 0);
    edit(
      (p) => mapClip(setVideoEdit(p, clip.id, { ramp: tidy }), clip.id, (c) => ({ ...c, durationLocked: true, duration: c.duration - visible + length })),
      { kind: 'update', options: { durations: { [clip.id]: Math.round(length * 100) / 100 } } },
    );
  };

  const run = async (kind: 'split' | 'freeze' | 'still'): Promise<void> => {
    if (playhead === null) {
      return;
    }
    setBusy(kind);
    try {
      if (kind === 'split') {
        const cut = splitClip(session.project, clip.id, playhead);
        if (cut) {
          edit(() => cut.project, { kind: 'update' });
          toast.success('Vídeo dividido en dos');
        }
      } else if (kind === 'freeze') {
        const still = await rpc<StillPhoto>('video.still', { project: session.project, clipId: clip.id, at: playhead, forFilm: true }).promise;
        const frozenFilm = freezeFrame(session.project, clip.id, playhead, still, 2.5);
        if (frozenFilm) {
          edit(() => frozenFilm.project, { kind: 'update', options: { durations: frozenFilm.durations } });
          toast.success('Fotograma congelado');
        }
      } else {
        const r = await rpc<StillPhoto>('video.still', { project: session.project, clipId: clip.id, at: playhead }).promise;
        toast.success('Foto guardada', { description: r.path });
      }
    } catch (e) {
      toast.error(kind === 'split' ? 'No se ha podido dividir' : kind === 'freeze' ? 'No se ha podido congelar' : 'No se ha podido guardar la foto', { description: errorMessage(e) });
    } finally {
      setBusy(null);
    }
  };

  const splitOk = canSplitAt(playhead, clip.duration);
  const speedActive = Math.abs(speed - 1) > 1e-6 || !!video.reverse || frozen || !!ramp;
  const turnActive = (video.rotate ?? 0) !== 0 || !!video.flipHorizontal || !!video.flipVertical;

  return (
    <div className="space-y-2.5" data-testid="video-tools">
      <h3 className="text-sm font-medium">Herramientas de vídeo</h3>

      <Tool icon={<Gauge />} title="Velocidad" summary={frozen ? 'Congelada' : ramp ? 'Rampa' : speedActive ? `${video.reverse ? 'Al revés · ' : ''}${speed === 1 ? 'normal' : speedName(speed).factor}` : 'Normal'} active={speedActive}>
        <div>
          <div className="mb-1 flex items-baseline justify-between">
            <span className="text-sm font-medium">{ramp ? 'Rampa de velocidad' : name.name}</span>
            <span className="text-sm tabular text-accent-text">{ramp ? `media ${speedName(speed).factor || '1×'}` : name.factor}</span>
          </div>
          <Slider
            aria-label="Velocidad"
            disabled={!!ramp}
            min={0}
            max={SPEED_STOPS.length - 1}
            step={1}
            value={[stopIndex]}
            onValueChange={([v]) => v !== undefined && setDraftSpeed(SPEED_STOPS[v] ?? 1)}
            onValueCommit={([v]) => v !== undefined && setSpeed(SPEED_STOPS[v] ?? 1)}
          />
          <div className="flex justify-between text-[11px] text-muted-foreground">
            <span>Lenta</span>
            <span>Normal</span>
            <span>Rápida</span>
          </div>
          <p className="mt-1.5 text-xs text-muted-foreground">Dura {seconds1(visible)} s en la película.</p>
        </div>
        <div className="space-y-2.5" data-testid="ramp-block">
          <div>
            <h4 className="text-sm font-medium">Rampa de velocidad</h4>
            <p className="text-xs text-muted-foreground">La velocidad cambia durante la escena. El sonido de la escena se quita.</p>
          </div>
          <div className="flex flex-wrap gap-1.5" role="group" aria-label="Rampas de velocidad">
            {RAMP_PRESETS.map((r) => (
              <Button key={r.id} variant={rampPresetOf(ramp) === r.id ? 'primary' : 'secondary'} className="h-8 px-3" aria-pressed={rampPresetOf(ramp) === r.id} onClick={() => applyRamp(r.keys.map((k) => ({ ...k })))}>
                {r.label}
              </Button>
            ))}
          </div>
          {ramp ? (
            <>
              <RampEditor keys={ramp} onChange={applyRamp} />
              <Button variant="ghost" className="w-full" onClick={() => applyRamp(null)}>
                Quitar la rampa
              </Button>
            </>
          ) : null}
        </div>
        {shownSpeed < 0.95 || ramp ? <SlowQualityPicker clip={clip} quality={video.slowQuality ?? 'auto'} onChange={(q) => change({ slowQuality: q })} /> : null}
        <Switchy label="Reproducir al revés" checked={!!video.reverse} onChange={(on) => change({ reverse: on })} />
        <Switchy label="Congelar la imagen" hint="Se queda con la imagen del principio del recorte, sin sonido." checked={frozen} onChange={(on) => change({ freeze: on })} />
        {clip.hasAudio && (clip.volume ?? 1) > 0 && !frozen && soundDroppedFor(clip) ? <p className="rounded-lg bg-background/60 px-3 py-2 text-xs text-muted-foreground">Con esta velocidad o esta rampa el sonido del vídeo se quita para que no suene raro.</p> : null}
      </Tool>

      <Tool icon={<Vibrate />} title="Estabilizar" summary={STABILIZE_SUMMARY[stabilize]} active={stabilize !== 'off'} open={stabOpen} onOpenChange={setStabOpen}>
        {shaky && stabilize === 'off' ? (
          <div className="flex items-center gap-3 rounded-lg bg-accent/10 p-3 ring-1 ring-accent/30">
            <Sparkles className="size-4 shrink-0 text-accent-text" />
            <p className="flex-1 text-xs">Este vídeo tiembla bastante. Estabilizarlo suele mejorarlo.</p>
            <Button size="default" className="h-8 px-3" variant="primary" onClick={() => change({ stabilize: 'normal' })}>
              Estabilizar
            </Button>
          </div>
        ) : null}
        <Segmented
          label="Estabilizar"
          className="w-full [&>button]:flex-1 [&>button]:px-1"
          value={stabilize}
          onChange={(v) => change({ stabilize: v })}
          options={[
            { value: 'off', label: 'No' },
            { value: 'soft', label: 'Suave' },
            { value: 'normal', label: 'Normal' },
            { value: 'strong', label: 'Fuerte' },
          ]}
        />
        <p className="text-xs text-muted-foreground">Quita el temblor de la cámara. Recorta un poco los bordes; cuanto más fuerte, más recorta. La primera vez tarda unos segundos.</p>
      </Tool>

      <Tool icon={<RotateCw />} title="Girar y voltear" summary={turnActive ? `${video.rotate ? `${video.rotate}°` : ''}${video.flipHorizontal ? ' ↔' : ''}${video.flipVertical ? ' ↕' : ''}`.trim() : 'No'} active={turnActive}>
        <div className="grid grid-cols-4 gap-2">
          <Button variant="secondary" aria-label="Girar a la izquierda" onClick={() => change({ rotate: turned(video.rotate, -1) })}>
            <RotateCcw />
          </Button>
          <Button variant="secondary" aria-label="Girar a la derecha" onClick={() => change({ rotate: turned(video.rotate, 1) })}>
            <RotateCw />
          </Button>
          <Button variant={video.flipHorizontal ? 'primary' : 'secondary'} aria-label="Voltear en horizontal" aria-pressed={!!video.flipHorizontal} onClick={() => change({ flipHorizontal: !video.flipHorizontal })}>
            <FlipVertical2 />
          </Button>
          <Button variant={video.flipVertical ? 'primary' : 'secondary'} aria-label="Voltear en vertical" aria-pressed={!!video.flipVertical} onClick={() => change({ flipVertical: !video.flipVertical })}>
            <FlipHorizontal2 />
          </Button>
        </div>
        {turnActive ? (
          <Button variant="ghost" className="w-full" onClick={() => change({ rotate: 0, flipHorizontal: false, flipVertical: false })}>
            Dejarlo como estaba
          </Button>
        ) : (
          <p className="text-xs text-muted-foreground">Gira un cuarto de vuelta o voltea la imagen, por ejemplo si el móvil grabó torcido.</p>
        )}
      </Tool>

      <Tool icon={<Waves />} title="Limpiar la imagen" summary={DENOISE_SUMMARY[video.denoise ?? 'off']} active={(video.denoise ?? 'off') !== 'off'}>
        <Segmented
          label="Quitar ruido"
          className="w-full [&>button]:flex-1 [&>button]:px-1"
          value={video.denoise ?? 'off'}
          onChange={(v) => change({ denoise: v })}
          options={[
            { value: 'off', label: 'No' },
            { value: 'light', label: 'Poco' },
            { value: 'strong', label: 'Mucho' },
          ]}
        />
        <p className="text-xs text-muted-foreground">Quita el grano de los vídeos grabados con poca luz. Si el vídeo sale entrelazado, Muninn lo arregla solo.</p>
      </Tool>

      <Tool icon={<Eraser />} title="Borrar objetos del vídeo" summary={activeErases(erasesOf(clip)).length > 0 ? `${activeErases(erasesOf(clip)).length}` : 'No'} active={activeErases(erasesOf(clip)).length > 0}>
        <VideoEraseTool clip={clip} onChange={(ops) => change({ erase: ops })} />
      </Tool>

      <Section title="Cortar y fotogramas" hint={playhead === null ? 'Lleva el cursor de la película hasta el momento que quieras.' : `Cursor a ${seconds1(playhead)} s del inicio de esta escena.`}>
        <div className="grid grid-cols-1 gap-2">
          <Button variant="secondary" disabled={!splitOk || busy !== null} onClick={() => void run('split')} title={splitOk ? undefined : 'Deja unos instantes a cada lado'}>
            <Scissors /> Cortar aquí
          </Button>
          <Button variant="secondary" disabled={playhead === null || busy !== null} onClick={() => void run('freeze')}>
            <Snowflake /> Congelar este fotograma
          </Button>
          <Button variant="ghost" disabled={playhead === null || busy !== null} onClick={() => void run('still')}>
            <Camera /> Guardar fotograma como foto
          </Button>
        </div>
      </Section>
    </div>
  );
}
