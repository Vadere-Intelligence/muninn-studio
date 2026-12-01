import { Lock, LockOpen, X } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Slider } from '@/components/ui/slider';
import { Tip } from '@/components/ui/tooltip';
import { seconds1 } from '@/lib/edit';
import { cn } from '@/lib/utils';

export function Section({ title, hint, children, className }: { title: string; hint?: string; children: React.ReactNode; className?: string }): React.JSX.Element {
  return (
    <section className={cn('space-y-2.5', className)}>
      <div>
        <h3 className="text-sm font-medium">{title}</h3>
        {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
      </div>
      {children}
    </section>
  );
}

/**
 * Seconds control: slider plus a lock. Moving the slider locks the value ("this one stays as I set it");
 * unlocking hands it back to Muninn ("Auto").
 */
export function SecondsLock({
  label,
  value,
  locked,
  min,
  max,
  step = 0.1,
  autoLabel = 'Auto',
  onCommit,
  onUnlock,
}: {
  label: string;
  value: number;
  locked: boolean;
  min: number;
  max: number;
  step?: number;
  autoLabel?: string;
  onCommit: (seconds: number) => void;
  onUnlock: () => void;
}): React.JSX.Element {
  const [draft, setDraft] = React.useState<number | null>(null);
  const shown = draft ?? value;
  return (
    <div className="flex items-center gap-3">
      <Slider
        aria-label={label}
        min={min}
        max={max}
        step={step}
        value={[Math.min(max, Math.max(min, shown))]}
        onValueChange={([v]) => setDraft(v ?? null)}
        onValueCommit={([v]) => {
          setDraft(null);
          if (v !== undefined) {
            onCommit(v);
          }
        }}
        className={cn(!locked && draft === null ? 'opacity-70' : '')}
      />
      <span className={cn('w-14 shrink-0 text-right text-sm tabular', locked || draft !== null ? 'text-foreground' : 'text-muted-foreground')}>{locked || draft !== null ? `${seconds1(shown)} s` : autoLabel}</span>
      <Tip label={locked ? 'Fijada: Muninn no la cambiará. Pulsa para soltarla' : 'Automática. Pulsa para fijarla tal como está'}>
        <Button
          variant={locked ? 'primary' : 'secondary'}
          size="icon"
          className="size-10"
          aria-label={locked ? `Soltar ${label.toLowerCase()}` : `Fijar ${label.toLowerCase()}`}
          aria-pressed={locked}
          onClick={() => (locked ? onUnlock() : onCommit(value))}
        >
          {locked ? <Lock /> : <LockOpen />}
        </Button>
      </Tip>
    </div>
  );
}

export function Shell({ title, subtitle, onClose, children }: { title: string; subtitle?: string; onClose: () => void; children: React.ReactNode }): React.JSX.Element {
  return (
    <aside className="flex h-full w-[348px] shrink-0 flex-col border-l border-border bg-surface/80 backdrop-blur-sm" aria-label={title}>
      <header className="flex h-14 shrink-0 items-center justify-between gap-2 px-5">
        <div className="min-w-0">
          <h2 className="truncate font-display text-lg font-semibold tracking-tight">{title}</h2>
          {subtitle ? <p className="-mt-0.5 truncate text-xs text-muted-foreground">{subtitle}</p> : null}
        </div>
        <Button variant="ghost" size="icon" className="size-9" onClick={onClose} aria-label="Cerrar el panel">
          <X />
        </Button>
      </header>
      <div className="min-h-0 flex-1 space-y-6 overflow-y-auto px-5 pb-6 pt-1">{children}</div>
    </aside>
  );
}

