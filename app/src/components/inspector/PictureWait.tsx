import * as React from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import { useLasting } from '@/lib/lasting';

/** Takes the place of a picture of a dialog until it is there: a grey block of its size and, if it lasts, a line that says what is being done. */
export function PictureWait({ text, testId }: { text: string; testId?: string }): React.JSX.Element {
  const tell = useLasting(true);
  return (
    <div className="absolute inset-0 grid place-items-center" role="status" aria-busy="true" data-testid={testId}>
      <Skeleton className="absolute inset-0 rounded-none" />
      {tell ? (
        <span className="relative flex items-center gap-2 rounded-full bg-black/70 px-3 py-1 text-xs text-white">
          <Spinner className="size-3.5" /> {text}
        </span>
      ) : (
        <span className="sr-only">{text}</span>
      )}
    </div>
  );
}
