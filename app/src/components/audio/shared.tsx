import * as React from 'react';
import { Slider } from '@/components/ui/slider';
import { f, t } from '@/lib/i18n';
import { cn } from '@/lib/utils';

/** What the audio panel needs from the player. */
export interface Transport {
  time: () => number;
  play: () => void;
  pause: () => void;
  seek: (t: number) => void;
  duration: number;
  isPlaying: () => boolean;
}

export const TRACK_COLOR: Record<string, string> = {
  voice: 'var(--accent)',
  effects: '#6ea8ff',
  original: '#7fd3a7',
  music: 'var(--accent)',
};

export function Field({ label, value, children, className }: { label: string; value?: string; children: React.ReactNode; className?: string }): React.JSX.Element {
  return (
    <div className={cn('space-y-1.5', className)}>
      <div className="flex items-baseline justify-between gap-3">
        <span className="text-sm font-medium">{label}</span>
        {value ? <span className="text-xs tabular text-muted-foreground">{value}</span> : null}
      </div>
      {children}
    </div>
  );
}

/** A slider that only commits when released, so dragging does not rebuild the mix at every step. */
export function CommitSlider({ label, value, min, max, step, onCommit, format }: { label: string; value: number; min: number; max: number; step: number; onCommit: (v: number) => void; format: (v: number) => string }): React.JSX.Element {
  const [draft, setDraft] = React.useState<number | null>(null);
  // with the keys the slider says «committed» before it says «changed»: that late change must not hold the thumb when the value changes (an undo)
  const sent = React.useRef<number | null>(null);
  const shown = draft ?? value;
  return (
    <Field label={label} value={format(shown)}>
      <Slider
        aria-label={label}
        min={min}
        max={max}
        step={step}
        value={[Math.min(max, Math.max(min, shown))]}
        onValueChange={([v]) => {
          if (v !== sent.current) {
            sent.current = null;
            setDraft(v ?? null);
          }
        }}
        onValueCommit={([v]) => {
          setDraft(null);
          if (v !== undefined) {
            sent.current = v;
            onCommit(v);
          }
        }}
      />
    </Field>
  );
}

export const percent = (v: number): string => f.percent(v);
export const secs = (v: number): string => t('common.seconds_short', { value: f.number(v, 1) });
