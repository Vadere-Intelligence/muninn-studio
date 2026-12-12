import { RotateCcw, Volume2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { useT } from '@/lib/i18n';
import { isMotionPhoto, minVisibleSeconds, motionModeOf, motionStillReason, type MotionStillReason, setMotionMode, setMotionSound, setMotionStabilize } from '@/lib/motion';
import type { Session } from '@/lib/session';
import type { Clip, Film, MotionMode } from '@/lib/types';
import { useServerCapabilities } from '@/lib/serverInfo';
import type { TKey } from '@/locales';

export const MOTION_LABEL: Record<MotionMode, TKey> = {
  still: 'inspector.motion.still',
  motion: 'inspector.motion.motion',
  'motion-still': 'inspector.motion.motionStill',
};

export const MOTION_BLOCKED: Record<MotionStillReason, TKey> = {
  faceBlur: 'inspector.motion.blocked.faceBlur',
  erase: 'inspector.motion.blocked.erase',
  spots: 'inspector.motion.blocked.spots',
  portrait: 'inspector.motion.blocked.portrait',
  backgroundBlur: 'inspector.motion.blocked.backgroundBlur',
  aiMask: 'inspector.motion.blocked.aiMask',
};

function Switchy({ label, hint, checked, disabled, onChange }: { label: string; hint?: string; checked: boolean; disabled?: boolean; onChange: (on: boolean) => void }): React.JSX.Element {
  return (
    <label className="flex min-h-10 items-center justify-between gap-4">
      <span>
        <span className="block text-sm font-medium">{label}</span>
        {hint ? <span className="block text-xs text-muted-foreground">{hint}</span> : null}
      </span>
      <Switch checked={checked} disabled={disabled} onCheckedChange={onChange} aria-label={label} />
    </label>
  );
}

/** «Foto en movimiento»: how the scenes that carry a clip show it. Works for one scene or for several at once. */
export function MotionSection({ session, film, clips }: { session: Session; film: Film; clips: Clip[] }): React.JSX.Element | null {
  const { t, f } = useT();
  const [draft, setDraft] = useState<number | null>(null);
  const canStabilize = useServerCapabilities()?.stabilize !== false;
  const motion = clips.filter(isMotionPhoto);
  if (motion.length === 0) {
    return null;
  }
  const ids = motion.map((c) => c.id);
  const modes = new Set(motion.map((c) => motionModeOf(film, c)));
  const shown: MotionMode | 'mixed' = modes.size === 1 ? [...modes][0]! : 'mixed';
  const own = motion.filter((c) => c.motion?.mode != null);
  const follows = own.length === 0;
  const playing = motion.filter((c) => motionModeOf(film, c) !== 'still');
  const withSound = playing.filter((c) => c.motion?.hasAudio);
  const soundOn = withSound.length > 0 && withSound.every((c) => c.motion?.sound);
  const volume = draft ?? (withSound.length > 0 ? withSound.reduce((s, c) => s + (c.motion?.volume ?? 1), 0) / withSound.length : 1);
  const stabilised = playing.length > 0 && playing.every((c) => c.motion?.stabilize);
  const atLeast = Math.max(0, ...playing.map((c) => minVisibleSeconds(film, c)));
  const edit = session.edit;
  const blocked = [...new Set(motion.map(motionStillReason).filter((r): r is MotionStillReason => r !== null))];

  return (
    <Section title={t('inspector.motion.title')} hint={t('inspector.motion.hint')}>
      <Segmented
        label={t('inspector.motion.title')}
        className="w-full [&>button]:flex-1"
        value={shown}
        onChange={(m) => {
          if (m !== 'mixed') {
            edit((p) => setMotionMode(p, ids, m), { kind: 'update' });
          }
        }}
        options={[
          { value: 'still', label: t(MOTION_LABEL.still) },
          { value: 'motion', label: t(MOTION_LABEL.motion) },
          { value: 'motion-still', label: t(MOTION_LABEL['motion-still']) },
        ]}
      />
      <div className="flex min-h-8 items-center justify-between gap-2">
        <p className="min-w-0 text-xs text-muted-foreground">
          {follows ? (shown === 'mixed' ? t('inspector.motion.followsMixed') : t('inspector.motion.follows', { mode: t(MOTION_LABEL[shown]) })) : t('inspector.motion.own')}
        </p>
        {follows ? null : (
          <Button variant="ghost" className="h-8 shrink-0 px-2 text-xs" onClick={() => edit((p) => setMotionMode(p, ids, null), { kind: 'update' })}>
            <RotateCcw /> {t('inspector.motion.followFilm')}
          </Button>
        )}
      </div>
      {blocked.length > 0 ? (
        <p className="text-xs text-muted-foreground" role="note">
          {t('inspector.motion.blocked', { reasons: blocked.map((r) => t(MOTION_BLOCKED[r])).join(', '), count: motion.filter((c) => motionStillReason(c) !== null).length })}
        </p>
      ) : null}
      {playing.length > 0 ? (
        <>
          <p className="text-xs text-muted-foreground">{t('inspector.motion.atLeast', { value: f.number(atLeast, 1) })}</p>
          <Switchy
            label={t('inspector.motion.sound')}
            hint={withSound.length === 0 ? t('inspector.motion.noSound') : undefined}
            checked={soundOn}
            disabled={withSound.length === 0}
            onChange={(on) => edit((p) => setMotionSound(p, withSound.map((c) => c.id), { sound: on }), { kind: 'update' })}
          />
          {soundOn ? (
            <div className="flex items-center gap-3">
              <Volume2 className="size-4 shrink-0 text-accent-text" />
              <Slider
                aria-label={t('inspector.motion.volume')}
                min={0}
                max={1}
                step={0.05}
                value={[volume]}
                onValueChange={([v]) => setDraft(v ?? null)}
                onValueCommit={([v]) => {
                  setDraft(null);
                  if (v !== undefined) {
                    edit((p) => setMotionSound(p, withSound.map((c) => c.id), { volume: v }), { kind: 'update' });
                  }
                }}
              />
              <span className="w-10 shrink-0 text-right text-sm tabular">{f.percent(volume)}</span>
            </div>
          ) : null}
          <Switchy label={t('inspector.motion.stabilize')} hint={canStabilize ? t('inspector.motion.stabilizeHint') : t('tools.stabilize.unavailable')} checked={stabilised} disabled={!canStabilize && !stabilised} onChange={(on) => edit((p) => setMotionStabilize(p, playing.map((c) => c.id), on), { kind: 'update' })} />
        </>
      ) : null}
    </Section>
  );
}
