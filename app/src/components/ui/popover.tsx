import { Popover as P } from 'radix-ui';
import * as React from 'react';
import { cn } from '@/lib/utils';

export const Popover = P.Root;
export const PopoverTrigger = P.Trigger;

export function PopoverContent({ className, align = 'start', sideOffset = 10, ...props }: React.ComponentProps<typeof P.Content>): React.JSX.Element {
  return (
    <P.Portal>
      <P.Content
        align={align}
        sideOffset={sideOffset}
        collisionPadding={16}
        className={cn('z-50 rounded-xl border border-border bg-surface p-6 shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:fade-in-0 data-[state=open]:zoom-in-95', className)}
        {...props}
      />
    </P.Portal>
  );
}
