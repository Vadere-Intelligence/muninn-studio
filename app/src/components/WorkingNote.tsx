import * as React from 'react';
import { Spinner } from '@/components/ui/spinner';
import { cn } from '@/lib/utils';

/** One line with a spinner, right under the control that started something slow, so the person sees that it is on its way. */
export function WorkingNote({ text, className }: { text: string; className?: string }): React.JSX.Element {
  return (
    <p role="status" aria-live="polite" className={cn('flex items-center gap-1.5 text-xs text-accent-text', className)}>
      <Spinner className="size-3.5" />
      {text}
    </p>
  );
}
