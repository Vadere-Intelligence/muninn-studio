import * as React from 'react';
import { useEffect, useState } from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { cn } from '@/lib/utils';
import { WORKING_DELAY_MS } from '@/lib/working';

/** What shows while something loads, only when it takes a while: content that comes at once never flashes a placeholder (its room is kept from the start). */
export function AfterAWhile({ className, children, ...props }: React.ComponentProps<'div'>): React.JSX.Element {
  return (
    <div className={cn('animate-in fade-in-0 fill-mode-backwards delay-300', className)} {...props}>
      {children}
    </div>
  );
}

/** True once `busy` has lasted long enough to be worth a spinner. */
export function useSlow(busy: boolean): boolean {
  const [slow, setSlow] = useState(false);
  useEffect(() => {
    if (!busy) {
      setSlow(false);
      return;
    }
    const timer = window.setTimeout(() => setSlow(true), WORKING_DELAY_MS);
    return () => window.clearTimeout(timer);
  }, [busy]);
  return busy && slow;
}

/** Grey rows in the place of a list that is on its way; `label` says what is loading to a screen reader. */
export function SkeletonRows({ rows, rowClassName, label, className }: { rows: number; rowClassName: string; label: string; className?: string }): React.JSX.Element {
  return (
    <AfterAWhile role="status" aria-busy="true" aria-label={label} className={className}>
      {Array.from({ length: rows }, (_, i) => (
        <Skeleton key={i} className={rowClassName} />
      ))}
    </AfterAWhile>
  );
}
