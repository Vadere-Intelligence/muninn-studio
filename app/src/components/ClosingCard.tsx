import { Loader2 } from 'lucide-react';
import * as React from 'react';
import { useT } from '@/lib/i18n';

/** The window is closing and its last save takes a while: says that Muninn is waiting for it, and the way out (R4-2). Over every dialog; it blocks nothing. */
export function ClosingCard(): React.JSX.Element {
  const { t } = useT();
  return (
    <div className="pointer-events-none fixed inset-0 z-[200] grid place-items-center p-6">
      <div role="alert" data-testid="closing-notice" className="flex max-w-[440px] items-start gap-4 rounded-2xl border border-border bg-surface p-5 text-foreground shadow-2xl">
        <Loader2 className="mt-0.5 size-5 shrink-0 animate-spin text-accent-text" />
        <div className="space-y-1">
          <p className="font-medium">{t('misc.app.closingTitle')}</p>
          <p className="text-sm text-muted-foreground">{t('misc.app.closingBody')}</p>
        </div>
      </div>
    </div>
  );
}
