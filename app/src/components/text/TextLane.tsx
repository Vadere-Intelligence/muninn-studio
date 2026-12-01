import { Type } from 'lucide-react';
import * as React from 'react';
import type { PlanText } from 'muninn-renderer';
import { Tip } from '@/components/ui/tooltip';
import { cn } from '@/lib/utils';

/** Label cell of the text lane (same grid as the music lane). */
export function TextLabel({ count }: { count: number }): React.JSX.Element {
  return (
    <div className="flex h-7 items-center gap-1.5 text-xs text-muted-foreground">
      <Type className="size-3.5" />
      Textos{count > 0 ? <span className="tabular">{count}</span> : null}
    </div>
  );
}

/** Compact lane under the timeline: every text as a bar over the time it is on screen. Click to select and see it. */
export function TextLane({ texts, fps, duration, time, selectedId, onSelect, onAdd }: { texts: PlanText[]; fps: number; duration: number; time: number; selectedId: string | null; onSelect: (id: string) => void; onAdd: () => void }): React.JSX.Element {
  // Items that overlap in time go on separate rows (at most two shown: this is a glance, the editing happens in the preview).
  const rows: PlanText[][] = [[], []];
  for (const t of [...texts].sort((a, b) => a.startFrame - b.startFrame)) {
    const row = rows.find((r) => (r[r.length - 1] ? (r[r.length - 1] as PlanText).startFrame + (r[r.length - 1] as PlanText).frames <= t.startFrame : true)) ?? rows[1]!;
    row.push(t);
  }
  return (
    <div className="relative h-7 rounded-md bg-raised/60" aria-label="Textos de la película">
      {texts.length === 0 ? (
        <button type="button" onClick={onAdd} className="absolute inset-0 px-3 text-left text-xs text-muted-foreground transition-colors hover:text-accent-text">
          Aún no hay textos. Pulsa Texto para añadir uno.
        </button>
      ) : null}
      {rows.map((row, ri) =>
        row.map((t) => {
          const left = (t.startFrame / fps / duration) * 100;
          const width = Math.max(0.8, (t.frames / fps / duration) * 100);
          const label = t.item.text.replace(/^# /, '').split('\n')[0] ?? '';
          return (
            <Tip key={t.id} label={label}>
              <button
                type="button"
                onClick={() => onSelect(t.id)}
                aria-pressed={selectedId === t.id}
                aria-label={`Texto: ${label}`}
                className={cn(
                  'absolute h-3 overflow-hidden rounded-sm px-1 text-left text-[9px] leading-3 transition-colors',
                  ri === 0 ? 'top-0.5' : 'top-[15px]',
                  selectedId === t.id ? 'bg-accent text-accent-foreground' : t.item.auto ? 'bg-muted-foreground/35 text-foreground hover:bg-muted-foreground/55' : 'bg-accent/45 text-foreground hover:bg-accent/70',
                )}
                style={{ left: `${left}%`, width: `${Math.min(width, 100 - left)}%` }}
              >
                {width > 4 ? label : ''}
              </button>
            </Tip>
          );
        }),
      )}
      <span className="pointer-events-none absolute inset-y-0 w-px bg-foreground/60" style={{ left: `${(time / duration) * 100}%` }} />
    </div>
  );
}
