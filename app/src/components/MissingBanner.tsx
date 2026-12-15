import { ChevronDown, FileWarning, FolderSearch } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { baseName } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';

/** Shown under the header when files of the project are not where they were: offers to look for them in another folder. */
export function MissingBanner({ missing, busy, canRelink, onRelink }: { missing: string[]; busy: boolean; canRelink: boolean; onRelink: () => void }): React.JSX.Element | null {
  const { t } = useT();
  const [open, setOpen] = useState(false);
  if (missing.length === 0) {
    return null;
  }
  return (
    <div role="alert" data-testid="missing-banner" className="mx-6 mb-1 shrink-0 rounded-xl border border-border bg-raised px-4 py-2">
      <div className="flex items-center gap-3 text-sm">
        <FileWarning className="size-4 shrink-0 text-accent-text" />
        <span className="min-w-0 flex-1 truncate">{missing.length === 1 ? t('misc.missingBanner.one') : t('misc.missingBanner.many', { count: missing.length })}</span>
        <Button variant="ghost" className="h-8 px-2 text-xs" aria-expanded={open} onClick={() => setOpen((o) => !o)}>
          {t('misc.missingBanner.show')} <ChevronDown className={cn('transition-transform', open && 'rotate-180')} />
        </Button>
        {canRelink ? (
          <Button variant="primary" className="h-8 px-3 text-xs" disabled={busy} onClick={onRelink}>
            <FolderSearch /> {t('misc.missingBanner.relink')}
          </Button>
        ) : null}
      </div>
      {open ? (
        <ul className="mt-2 max-h-28 space-y-0.5 overflow-y-auto text-xs text-muted-foreground">
          {missing.map((m) => (
            <li key={m} style={{ contentVisibility: 'auto', containIntrinsicSize: 'auto 16px' }} className="truncate" title={m}>
              {baseName(m)}
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
