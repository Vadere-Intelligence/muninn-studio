import { AudioLines, Loader2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { choiceClass, Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Slider } from '@/components/ui/slider';
import { friendlyError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { useModelFeature } from '@/lib/modelFeatures';
import { isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import {
  canSeparate,
  CPU_SECONDS_PER_SECOND,
  GPU_SECONDS_PER_SECOND,
  isIdentity,
  LEVEL_STEP,
  MAX_LEVEL,
  presetOf,
  SEPARATION_PARTS,
  SEPARATION_PRESETS,
  separationKey,
  separationOf,
  separationRange,
  setSeparation,
  wantsSeparation,
  withLevel,
  type SeparationLevels,
  type SeparationPartId,
} from '@/lib/soundSeparation';
import type { Clip, Progress } from '@/lib/types';
import { MODEL_PACKS, packBytes } from '@shared/models';

interface SeparateInfo {
  available: boolean;
  gpu: boolean;
}

type Work = { state: 'idle' } | { state: 'working'; fraction: number } | { state: 'ready' } | { state: 'failed'; message: string };

/** What the engine says about the separation model and where it would run (asked once per run of the app). */
let infoCache: Promise<SeparateInfo> | null = null;
function useSeparateInfo(ready: boolean | null): SeparateInfo | null {
  const [info, setInfo] = useState<SeparateInfo | null>(null);
  useEffect(() => {
    if (ready !== true) {
      return;
    }
    let alive = true;
    infoCache ??= rpc<SeparateInfo>('sound.separateInfo', {}).promise.catch((e: unknown) => {
      infoCache = null;
      throw e;
    });
    void infoCache.then((i) => alive && setInfo(i)).catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [ready]);
  return info;
}

/**
 * «Separar sonido»: the sound of a video scene split into voices, music and noise, each with its own level from 0 to 150 %, and quick settings.
 * The split is made once per file and stretch in the background (cached by the engine); the levels are a plain edit of the scene, so undo and redo work.
 */
export function SoundSeparationSection({ session, clip }: { session: Session; clip: Clip }): React.JSX.Element | null {
  const { t, f } = useT();
  const ready = useModelFeature('sound-separation');
  const info = useSeparateInfo(ready);
  const levels = separationOf(clip);
  const wants = wantsSeparation(clip);
  const key = separationKey(clip);
  const [draft, setDraft] = useState<Partial<Record<SeparationPartId, number>>>({});
  const [work, setWork] = useState<Work>({ state: 'idle' });
  const call = useRef<CallHandle<unknown> | null>(null);
  const clipRef = useRef(clip);
  clipRef.current = clip;

  // The stems of the scene are made as soon as it asks for them (and again when the trim reaches outside what was separated). Cached ones answer at once.
  useEffect(() => {
    if (!wants || ready !== true) {
      setWork({ state: 'idle' });
      return;
    }
    let alive = true;
    setWork({ state: 'working', fraction: 0 });
    const handle = rpc<{ cached: boolean }>('sound.separate', { clip: clipRef.current }, (p: Progress) => {
      if (alive && p.task === 'separate' && p.total > 0) {
        setWork({ state: 'working', fraction: p.done / p.total });
      }
    });
    call.current = handle;
    void handle.promise
      .then((r) => {
        if (!alive) {
          return;
        }
        setWork({ state: 'ready' });
        if (!r.cached) {
          session.refreshAudio();
        }
      })
      .catch((e: unknown) => {
        if (alive && !isCancelled(e)) {
          setWork({ state: 'failed', message: friendlyError(e) });
        } else if (alive) {
          setWork({ state: 'idle' });
        }
      });
    return () => {
      // the stretch changed or the scene is no longer selected: the answer is of no interest here (the engine finishes a run that is under way, so the work is not lost)
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [wants, ready, key]);

  if (!canSeparate(clip)) {
    return null;
  }

  const unavailable = ready === false;
  const commit = (next: SeparationLevels): void => session.edit((p) => setSeparation(p, clip.id, next), { kind: 'none' });
  const shown = (part: SeparationPartId): number => draft[part] ?? levels[part];
  const preset = presetOf(levels);
  const range = separationRange(clip);
  const seconds = Math.max(0.1, range.end - range.start);
  const estimate = info ? seconds * (info.gpu ? GPU_SECONDS_PER_SECOND : CPU_SECONDS_PER_SECOND) + (info.gpu ? 4 : 1) : 0;
  const slow = info !== null && !info.gpu && estimate > 120;
  const packSize = packBytes(MODEL_PACKS.find((p) => p.id === 'sound-separation') ?? { id: '', files: [], licence: '', download: 'none' });

  return (
    <Section title={t('inspector.separate.title')} hint={t('inspector.separate.hint')} className="space-y-3">
      <div className="grid grid-cols-2 gap-2" role="group" aria-label={t('inspector.separate.presets')}>
        {SEPARATION_PRESETS.map((p) => {
          const on = preset === p.id;
          const blocked = unavailable && p.id !== 'original';
          return (
            <Button
              key={p.id}
              type="button"
              variant="secondary"
              className={`h-9 ${choiceClass(on)}`}
              aria-pressed={on}
              disabled={blocked}
              data-testid={`separate-preset-${p.id}`}
              onClick={() => {
                setDraft({});
                commit(p.levels);
              }}
            >
              {t(`inspector.separate.preset.${p.id}`)}
            </Button>
          );
        })}
      </div>
      <div className="space-y-1">
        {SEPARATION_PARTS.map((part) => (
          <div key={part} className="flex items-center gap-3">
            <span className="w-28 shrink-0 text-sm">{t(`inspector.separate.${part}`)}</span>
            <Slider
              aria-label={t(`inspector.separate.${part}`)}
              min={0}
              max={MAX_LEVEL}
              step={LEVEL_STEP}
              value={[shown(part)]}
              disabled={unavailable && isIdentity(levels)}
              onValueChange={([v]) => setDraft((d) => ({ ...d, [part]: v }))}
              onValueCommit={([v]) => {
                setDraft({});
                if (v !== undefined) {
                  commit(withLevel(levels, part, v));
                }
              }}
            />
            <span className="w-12 shrink-0 text-right text-sm tabular" data-testid={`separate-level-${part}`}>
              {f.percent(shown(part), 0)}
            </span>
          </div>
        ))}
      </div>
      {unavailable ? (
        <p className="text-xs text-muted-foreground" data-testid="separate-missing">
          {t('inspector.separate.modelMissing', { size: f.bytes(packSize) })}
        </p>
      ) : null}
      {work.state === 'working' ? (
        <div className="flex items-center gap-2 text-xs text-muted-foreground" role="status" data-testid="separate-progress">
          <Loader2 className="size-3.5 shrink-0 animate-spin" />
          <span className="min-w-0 flex-1">{t('inspector.separate.working', { percent: f.percent(work.fraction, 0) })}</span>
          <Button type="button" variant="ghost" className="h-7 px-2" onClick={() => call.current?.cancel()}>
            {t('inspector.separate.cancel')}
          </Button>
        </div>
      ) : null}
      {work.state === 'ready' ? (
        <p className="flex items-center gap-2 text-xs text-muted-foreground" data-testid="separate-ready">
          <AudioLines className="size-3.5 shrink-0 text-accent-text" /> {t('inspector.separate.ready')}
        </p>
      ) : null}
      {work.state === 'failed' ? (
        <p className="text-xs text-danger" role="alert">
          {t('inspector.separate.failed')} {work.message}
        </p>
      ) : null}
      {info && ready === true && work.state !== 'working' && work.state !== 'ready' ? (
        <p className="text-xs text-muted-foreground" data-testid="separate-estimate">
          {t(info.gpu ? 'inspector.separate.estimateGpu' : 'inspector.separate.estimateCpu', { time: f.duration(Math.ceil(estimate)) })}
          {slow ? ` ${t('inspector.separate.slow')}` : ''}
        </p>
      ) : null}
      <p className="text-xs text-muted-foreground">{t('inspector.separate.note')}</p>
    </Section>
  );
}
