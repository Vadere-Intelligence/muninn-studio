import * as React from 'react';
import { cn } from '@/lib/utils';

/** A grey block that breathes where something is still loading: give it the size of what will take its place. */
export function Skeleton({ className, ...props }: React.ComponentProps<'span'>): React.JSX.Element {
  return <span aria-hidden="true" data-testid="skeleton" className={cn('block animate-pulse rounded-lg bg-muted-foreground/25 motion-reduce:animate-none', className)} {...props} />;
}
