import { X } from 'lucide-react';
import { Dialog as D } from 'radix-ui';
import * as React from 'react';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';

export const Dialog = D.Root;

export function DialogContent({ className, children, title, description, closable = true, bodyClassName, ...props }: React.ComponentProps<typeof D.Content> & { title: string; description?: string; closable?: boolean; bodyClassName?: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <D.Portal>
      <D.Overlay className="fixed inset-0 z-40 bg-black/60 backdrop-blur-sm data-[state=open]:animate-in data-[state=open]:fade-in-0" />
      <D.Content
        className={cn(
          'fixed left-1/2 top-1/2 z-50 w-[min(520px,calc(100vw-48px))] -translate-x-1/2 -translate-y-1/2 rounded-xl border border-border bg-surface p-8 shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:fade-in-0 data-[state=open]:zoom-in-95',
          className,
        )}
        onInteractOutside={closable ? undefined : (e) => e.preventDefault()}
        onEscapeKeyDown={closable ? undefined : (e) => e.preventDefault()}
        {...props}
      >
        <D.Title className="font-display text-2xl font-semibold tracking-tight">{title}</D.Title>
        <D.Description className={description ? 'mt-1 text-sm text-muted-foreground' : 'sr-only'}>{description ?? title}</D.Description>
        <div className={cn('mt-6', bodyClassName)}>{children}</div>
        {closable ? (
          <D.Close className="absolute right-4 top-4 grid size-9 place-items-center rounded-lg text-muted-foreground hover:bg-raised hover:text-foreground" aria-label={t('common.close')}>
            <X className="size-4" />
          </D.Close>
        ) : null}
      </D.Content>
    </D.Portal>
  );
}
