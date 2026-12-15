import { Loader2 } from 'lucide-react';
import * as React from 'react';
import { cn } from '@/lib/utils';

/** The small spinner of something local (a button, a row) that is working. Say what it does in the text next to it. */
export function Spinner({ className }: { className?: string }): React.JSX.Element {
  return <Loader2 aria-hidden="true" className={cn('size-4 shrink-0 animate-spin', className)} />;
}
