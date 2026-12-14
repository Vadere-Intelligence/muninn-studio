import { Popover as P } from 'radix-ui';
import { X } from 'lucide-react';
import * as React from 'react';
import { useT } from '@/lib/i18n';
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

/**
 * The ✕ in the header of a panel-like popover. Esc and a click outside still close it;
 * this is the visible way out for people who do not know those. Closes through Radix, so
 * it works with controlled and uncontrolled popovers alike.
 */
export function PopoverCloseButton({ className, ...props }: React.ComponentProps<typeof P.Close>): React.JSX.Element {
  const { t } = useT();
  return (
    <P.Close
      aria-label={t('common.close')}
      title={t('common.close')}
      className={cn('grid size-8 shrink-0 place-items-center rounded-lg text-muted-foreground transition-colors hover:bg-raised hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring', className)}
      data-testid="popover-close"
      {...props}
    >
      <X className="size-4" />
    </P.Close>
  );
}
