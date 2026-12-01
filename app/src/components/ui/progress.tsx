import * as React from 'react';
import { cn } from '@/lib/utils';

/** Smooth progress bar (value 0..1). */
export function Progress({ value, className, label }: { value: number; className?: string; label: string }): React.JSX.Element {
  const pct = Math.round(Math.min(1, Math.max(0, value)) * 100);
  return (
    <div role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct} className={cn('relative h-2 w-full overflow-hidden rounded-full bg-raised', className)}>
      <div className="h-full rounded-full bg-accent transition-[width] duration-500 ease-out" style={{ width: `${pct}%` }} />
    </div>
  );
}
