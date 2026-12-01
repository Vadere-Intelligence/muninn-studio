import { Slider as S } from 'radix-ui';
import * as React from 'react';
import { cn } from '@/lib/utils';

/** Slider with a 40 px tall hit area (same height as the other controls). */
export function Slider({ className, 'aria-label': label, ...props }: React.ComponentProps<typeof S.Root>): React.JSX.Element {
  return (
    <S.Root className={cn('relative flex h-10 w-full touch-none items-center select-none', className)} {...props}>
      <S.Track className="relative h-1.5 grow overflow-hidden rounded-full bg-raised">
        <S.Range className="absolute h-full bg-accent" />
      </S.Track>
      <S.Thumb aria-label={label} className="block size-4 rounded-full border-2 border-accent bg-background shadow transition-transform hover:scale-110 focus-visible:scale-110" />
    </S.Root>
  );
}
