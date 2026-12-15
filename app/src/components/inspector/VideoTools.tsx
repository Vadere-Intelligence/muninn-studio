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
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { meanSpeed, type SpeedKey } from '@/lib/clipSpeed';
import { freezeFrame, mapClip, seconds1, splitClip, type StillPhoto } from '@/lib/edit';
import { useT } from '@/lib/i18n';
import { errorMessage, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Clip, VideoEdit } from '@/lib/types';
import {
  canSplitAt,
  editOf,
  isFrozen,
  looksShaky,
  RAMP_PRESETS,
  rampLabel,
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
import { useServerCapabilities } from '@/lib/serverInfo';
import { ModelOffer } from '@/components/ModelOffer';
import { useModelsRevision } from '@/lib/modelFeatures';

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

const SLOW_QUALITY_HINT = {
  auto: 'tools.video.hintAuto',
  blend: 'tools.video.hintBlend',
  flow: 'tools.video.hintFlow',
  rife: 'tools.video.hintRife',
} as const satisfies Record<SlowQuality, string>;

/** Slow-motion quality of a clip: what is used for the frames in between, how long preparing them takes and, while the AI computes them, its progress. */
function SlowQualityPicker({ clip, quality, onChange }: { clip: Clip; quality: SlowQuality; onChange: (q: SlowQuality) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [model, setModel] = useState<boolean | null>(null);
  const [progress, setProgress] = useState<number | null>(null);
  const models = useModelsRevision();
  useEffect(() => {
    let alive = true;
    rpc<{ rife: boolean }>('video.motion', {})
      .promise.then((r) => alive && setModel(r.rife))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [models]);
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
      <div className="text-sm font-medium">{t('tools.video.slowQuality')}</div>
      <Segmented<SlowQuality>
        label={t('tools.video.slowQuality')}
        value={quality}
        onChange={onChange}
        fill
        options={[
          { value: 'auto', label: t('tools.video.qualityAuto') },
          { value: 'blend', label: t('tools.video.qualityBlend') },
          { value: 'flow', label: t('tools.video.qualityFlow') },
          { value: 'rife', label: t('tools.video.qualityAi') },
        ]}
      />
      {needsModel ? <ModelOffer pack="slow-motion" note={t('tools.video.noModel')} className="space-y-2 rounded-lg bg-raised p-2.5" /> : <p className="text-xs text-muted-foreground">{t(SLOW_QUALITY_HINT[quality])}</p>}
      {progress !== null ? (
        <div role="progressbar" aria-label={t('tools.video.rifeProgressLabel')} aria-valuenow={Math.round(progress * 100)} aria-valuemin={0} aria-valuemax={100} className="space-y-1" data-testid="rife-progress">
          <div className="h-1.5 overflow-hidden rounded-full bg-raised">
            <div className="h-full bg-accent transition-[width]" style={{ width: `${Math.round(progress * 100)}%` }} />
          </div>
          <p className="text-xs text-muted-foreground">{t('tools.video.rifeProgress', { percent: f.percent(progress, 0) })}</p>
        </div>
      ) : null}
    </div>
  );
}

const STABILIZE_SUMMARY = { off: 'tools.video.stabOff', soft: 'tools.video.stabSoft', normal: 'tools.video.stabNormal', strong: 'tools.video.stabStrong' } as const;
const DENOISE_SUMMARY = { off: 'tools.video.denoiseOff', light: 'tools.video.denoiseLight', strong: 'tools.video.denoiseStrong' } as const;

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
  const { t } = useT();
  const { edit } = session;
  const video: VideoEdit = editOf(clip);
  const frozen = isFrozen(clip);
  const speed = speedOf(clip);
  const shaky = useShaky(clip);
  const stabilize = video.stabilize ?? 'off';
  // Without the stabiliser on this computer (the macOS build) the choice is off and says why; a scene already set to it can still be set back.
  const canStabilize = useServerCapabilities()?.stabilize !== false;
  const offerStabilize = canStabilize || stabilize !== 'off';
  const [busy, setBusy] = useState<'split' | 'freeze' | 'still' | null>(null);
  const [draftSpeed, setDraftSpeed] = useState<number | null>(null);
  const [stabOpen, setStabOpen] = useState(false);
  useEffect(() => {
    if (shaky && stabilize === 'off' && canStabilize) {
      setStabOpen(true);
    }
  }, [shaky, stabilize, clip.id, canStabilize]);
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
          toast.success(t('tools.video.splitDone'));
        }
      } else if (kind === 'freeze') {
        const still = await rpc<StillPhoto>('video.still', { project: session.project, clipId: clip.id, at: playhead, forFilm: true }).promise;
        const frozenFilm = freezeFrame(session.project, clip.id, playhead, still, 2.5);
        if (frozenFilm) {
          edit(() => frozenFilm.project, { kind: 'update', options: { durations: frozenFilm.durations } });
          toast.success(t('tools.video.frozenDone'));
        }
      } else {
        const r = await rpc<StillPhoto>('video.still', { project: session.project, clipId: clip.id, at: playhead }).promise;
        toast.success(t('tools.video.stillSaved'), { description: r.path });
      }
    } catch (e) {
      toast.error(kind === 'split' ? t('tools.video.splitFailed') : kind === 'freeze' ? t('tools.video.freezeFailed') : t('tools.video.stillFailed'), { description: errorMessage(e) });
    } finally {
      setBusy(null);
    }
  };

  const splitOk = canSplitAt(playhead, clip.duration);
  const speedActive = Math.abs(speed - 1) > 1e-6 || !!video.reverse || frozen || !!ramp;
  const turnActive = (video.rotate ?? 0) !== 0 || !!video.flipHorizontal || !!video.flipVertical;

  return (
    <div className="space-y-2.5" data-testid="video-tools">
      <h3 className="text-sm font-medium">{t('tools.video.tools')}</h3>

      <Tool icon={<Gauge />} title={t('tools.video.speed')} summary={frozen ? t('tools.video.summaryFrozen') : ramp ? t('tools.video.summaryRamp') : speedActive ? (video.reverse ? t('tools.video.summaryReverse', { speed: speed === 1 ? t('tools.video.summaryNormalLower') : speedName(speed).factor }) : speed === 1 ? t('tools.video.summaryNormalLower') : speedName(speed).factor) : t('tools.video.summaryNormal')} active={speedActive}>
        <div>
          <div className="mb-1 flex items-baseline justify-between">
            <span className="text-sm font-medium">{ramp ? t('tools.video.rampTitle') : name.name}</span>
            <span className="text-sm tabular text-accent-text">{ramp ? t('tools.video.rampMean', { factor: speedName(speed).factor || '1×' }) : name.factor}</span>
          </div>
          <Slider
            aria-label={t('tools.video.speed')}
            disabled={!!ramp}
            min={0}
            max={SPEED_STOPS.length - 1}
            step={1}
            value={[stopIndex]}
            onValueChange={([v]) => v !== undefined && setDraftSpeed(SPEED_STOPS[v] ?? 1)}
            onValueCommit={([v]) => v !== undefined && setSpeed(SPEED_STOPS[v] ?? 1)}
          />
          <div className="flex justify-between text-[11px] text-muted-foreground">
            <span>{t('tools.video.slow')}</span>
            <span>{t('tools.video.normal')}</span>
            <span>{t('tools.video.fast')}</span>
          </div>
          <p className="mt-1.5 text-xs text-muted-foreground">{t('tools.video.lasts', { value: seconds1(visible) })}</p>
        </div>
        <div className="space-y-2.5" data-testid="ramp-block">
          <div>
            <h4 className="text-sm font-medium">{t('tools.video.rampTitle')}</h4>
            <p className="text-xs text-muted-foreground">{t('tools.video.rampHint')}</p>
          </div>
          <div className="flex flex-wrap gap-1.5" role="group" aria-label={t('tools.video.rampsGroup')}>
            {RAMP_PRESETS.map((r) => (
              <Button key={r.id} variant={rampPresetOf(ramp) === r.id ? 'primary' : 'secondary'} className="h-8 px-3" aria-pressed={rampPresetOf(ramp) === r.id} onClick={() => applyRamp(r.keys.map((k) => ({ ...k })))}>
                {rampLabel(r.id)}
              </Button>
            ))}
          </div>
          {ramp ? (
            <>
              <RampEditor keys={ramp} onChange={applyRamp} />
              <Button variant="ghost" className="w-full" onClick={() => applyRamp(null)}>
                {t('tools.video.removeRamp')}
              </Button>
            </>
          ) : null}
        </div>
        {shownSpeed < 0.95 || ramp ? <SlowQualityPicker clip={clip} quality={video.slowQuality ?? 'auto'} onChange={(q) => change({ slowQuality: q })} /> : null}
        <Switchy label={t('tools.video.reverse')} checked={!!video.reverse} onChange={(on) => change({ reverse: on })} />
        <Switchy label={t('tools.video.freeze')} hint={t('tools.video.freezeHint')} checked={frozen} onChange={(on) => change({ freeze: on })} />
        {clip.hasAudio && (clip.volume ?? 1) > 0 && !frozen && soundDroppedFor(clip) ? <p className="rounded-lg bg-background/60 px-3 py-2 text-xs text-muted-foreground">{t('tools.video.soundDropped')}</p> : null}
      </Tool>

      <Tool icon={<Vibrate />} title={t('tools.video.stabilize')} summary={t(STABILIZE_SUMMARY[stabilize])} active={stabilize !== 'off'} open={stabOpen} onOpenChange={setStabOpen}>
        {shaky && stabilize === 'off' && canStabilize ? (
          <div className="flex items-center gap-3 rounded-lg bg-accent/10 p-3 ring-1 ring-accent/30">
            <Sparkles className="size-4 shrink-0 text-accent-text" />
            <p className="flex-1 text-xs">{t('tools.video.shaky')}</p>
            <Button size="default" className="h-8 px-3" variant="primary" onClick={() => change({ stabilize: 'normal' })}>
              {t('tools.video.stabilize')}
            </Button>
          </div>
        ) : null}
        <Segmented
          label={t('tools.video.stabilize')}
          className="w-full [&>button]:flex-1 [&>button]:px-1"
          value={stabilize}
          disabled={!offerStabilize}
          onChange={(v) => change({ stabilize: v })}
          options={[
            { value: 'off', label: t('tools.video.stabOff') },
            { value: 'soft', label: t('tools.video.stabSoft') },
            { value: 'normal', label: t('tools.video.stabNormal') },
            { value: 'strong', label: t('tools.video.stabStrong') },
          ]}
        />
        <p className="text-xs text-muted-foreground" data-testid={canStabilize ? undefined : 'stabilize-unavailable'}>{canStabilize ? t('tools.video.stabilizeHint') : t('tools.stabilize.unavailable')}</p>
      </Tool>

      <Tool icon={<RotateCw />} title={t('tools.video.turn')} summary={turnActive ? `${video.rotate ? `${video.rotate}°` : ''}${video.flipHorizontal ? ' ↔' : ''}${video.flipVertical ? ' ↕' : ''}`.trim() : t('tools.video.turnNone')} active={turnActive}>
        <div className="grid grid-cols-4 gap-2">
          <Button variant="secondary" aria-label={t('tools.video.rotateLeft')} onClick={() => change({ rotate: turned(video.rotate, -1) })}>
            <RotateCcw />
          </Button>
          <Button variant="secondary" aria-label={t('tools.video.rotateRight')} onClick={() => change({ rotate: turned(video.rotate, 1) })}>
            <RotateCw />
          </Button>
          <Button variant={video.flipHorizontal ? 'primary' : 'secondary'} aria-label={t('tools.video.flipH')} aria-pressed={!!video.flipHorizontal} onClick={() => change({ flipHorizontal: !video.flipHorizontal })}>
            <FlipVertical2 />
          </Button>
          <Button variant={video.flipVertical ? 'primary' : 'secondary'} aria-label={t('tools.video.flipV')} aria-pressed={!!video.flipVertical} onClick={() => change({ flipVertical: !video.flipVertical })}>
            <FlipHorizontal2 />
          </Button>
        </div>
        {turnActive ? (
          <Button variant="ghost" className="w-full" onClick={() => change({ rotate: 0, flipHorizontal: false, flipVertical: false })}>
            {t('tools.video.turnReset')}
          </Button>
        ) : (
          <p className="text-xs text-muted-foreground">{t('tools.video.turnHint')}</p>
        )}
      </Tool>

      <Tool icon={<Waves />} title={t('tools.video.clean')} summary={t(DENOISE_SUMMARY[video.denoise ?? 'off'])} active={(video.denoise ?? 'off') !== 'off'}>
        <Segmented
          label={t('tools.video.denoise')}
          className="w-full [&>button]:flex-1 [&>button]:px-1"
          value={video.denoise ?? 'off'}
          onChange={(v) => change({ denoise: v })}
          options={[
            { value: 'off', label: t('tools.video.denoiseOff') },
            { value: 'light', label: t('tools.video.denoiseLight') },
            { value: 'strong', label: t('tools.video.denoiseStrong') },
          ]}
        />
        <p className="text-xs text-muted-foreground">{t('tools.video.denoiseHint')}</p>
      </Tool>

      <Tool icon={<Eraser />} title={t('tools.video.erase')} summary={activeErases(erasesOf(clip)).length > 0 ? `${activeErases(erasesOf(clip)).length}` : t('tools.video.eraseNone')} active={activeErases(erasesOf(clip)).length > 0}>
        <VideoEraseTool clip={clip} onChange={(ops) => change({ erase: ops })} />
      </Tool>

      <Section title={t('tools.video.cutTitle')} hint={playhead === null ? t('tools.video.cutHintNone') : t('tools.video.cutHint', { value: seconds1(playhead) })}>
        <div className="grid grid-cols-1 gap-2">
          <Button variant="secondary" disabled={!splitOk || busy !== null} onClick={() => void run('split')} title={splitOk ? undefined : t('tools.video.cutTip')}>
            <Scissors /> {t('tools.video.cutHere')}
          </Button>
          <Button variant="secondary" disabled={playhead === null || busy !== null} onClick={() => void run('freeze')}>
            {busy === 'freeze' ? <Spinner /> : <Snowflake />} {t('tools.video.freezeFrame')}
          </Button>
          <Button variant="ghost" disabled={playhead === null || busy !== null} onClick={() => void run('still')}>
            {busy === 'still' ? <Spinner /> : <Camera />} {t('tools.video.saveFrame')}
          </Button>
        </div>
      </Section>
    </div>
  );
}
