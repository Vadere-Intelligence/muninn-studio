import { Tooltip as T } from 'radix-ui';
import * as React from 'react';

/** Tooltip with an optional keyboard shortcut shown as a key cap. */
export function Tip({ label, shortcut, children, side = 'top' }: { label: string; shortcut?: string; children: React.ReactNode; side?: 'top' | 'bottom' | 'left' | 'right' }): React.JSX.Element {
  return (
    <T.Root delayDuration={350}>
      <T.Trigger asChild>{children}</T.Trigger>
      <T.Portal>
        <T.Content
          side={side}
          sideOffset={8}
          className="z-50 flex items-center gap-2 rounded-lg border border-border bg-raised px-3 py-1.5 text-xs text-foreground shadow-xl data-[state=delayed-open]:animate-in data-[state=delayed-open]:fade-in-0 data-[state=delayed-open]:zoom-in-95"
        >
          {label}
          {shortcut ? <kbd className="rounded bg-background px-1.5 py-0.5 font-sans text-[11px] text-muted-foreground">{shortcut}</kbd> : null}
        </T.Content>
      </T.Portal>
    </T.Root>
  );
}

export const TooltipProvider = T.Provider;
