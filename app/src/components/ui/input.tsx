import * as React from 'react';
import { cn } from '@/lib/utils';

export function Input({ className, ...props }: React.ComponentProps<'input'>): React.JSX.Element {
  return (
    <input
      className={cn('h-10 w-24 rounded-lg border border-border bg-raised px-3 text-sm tabular text-foreground placeholder:text-muted-foreground disabled:opacity-45 select-text', className)}
      {...props}
    />
  );
}
