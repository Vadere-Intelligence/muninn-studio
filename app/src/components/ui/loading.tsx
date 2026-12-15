import * as React from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { cn } from '@/lib/utils';

/** What shows while something loads, only when it takes a while: content that comes at once never flashes a placeholder (its room is kept from the start). */
export function AfterAWhile({ className, children, ...props }: React.ComponentProps<'div'>): React.JSX.Element {
  return (
    <div className={cn('animate-in fade-in-0 fill-mode-backwards delay-300', className)} {...props}>
      {children}
    </div>
  );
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
