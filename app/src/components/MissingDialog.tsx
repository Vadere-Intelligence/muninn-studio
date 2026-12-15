import { FolderSearch } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { baseName, folderName } from '@/lib/format';
import { useT } from '@/lib/i18n';
import type { RelinkDoubt } from '@/lib/types';

interface Props {
  open: boolean;
  missing: string[];
  /** How many files the film uses, with those that are there. */
  total: number;
  /** Where a file was, when the project names it by another path now. */
  lastPlaces: Readonly<Record<string, string>>;
  /** Files with the same name that the last search did not take. */
  doubts: Readonly<Record<string, RelinkDoubt>>;
  /** How many files the last search found; null before the first one. */
  found: number | null;
  busy: boolean;
  canRelink: boolean;
  onRelink: () => void;
  onClose: () => void;
}

/** Shown when a film opens without some (or any) of its files, and after a search that did not find them all: which ones, where they were, and a way to look for them. */
export function MissingDialog({ open, missing, total, lastPlaces, doubts, found, busy, canRelink, onRelink, onClose }: Props): React.JSX.Element {
  const { t } = useT();
  const all = missing.length >= total;
  return (
    <Dialog open={open} onOpenChange={(o) => (o ? undefined : onClose())}>
      <DialogContent
        role="alertdialog"
        title={all ? t('misc.missingDialog.titleAll') : t('misc.missingDialog.title', { count: missing.length, total })}
        description={all ? t('misc.missingDialog.bodyAll') : t('misc.missingDialog.body')}
        className="w-[min(600px,calc(100vw-48px))]"
        onInteractOutside={(e) => e.preventDefault()}
        data-testid="missing-dialog"
      >
        <div className="space-y-4">
          <p role="status" data-testid="missing-result" className={found === null ? 'sr-only' : 'rounded-lg bg-raised px-3 py-2 text-sm'}>
            {found === null ? '' : found === 0 ? t('misc.missingDialog.foundNone') : t('misc.missingDialog.found', { count: found })}
          </p>
          <ul tabIndex={0} aria-label={t('misc.missingDialog.list')} className="max-h-[min(240px,35vh)] space-y-2 overflow-y-auto rounded-lg border border-border p-3 text-sm">
            {missing.map((path) => {
              const place = lastPlaces[path] ?? path;
              const doubt = doubts[path];
              return (
                <li key={path} title={place} style={{ contentVisibility: 'auto', containIntrinsicSize: 'auto 36px' }}>
                  <p className="truncate font-medium">{baseName(place)}</p>
                  <p className="truncate text-xs text-muted-foreground">{t('misc.missingDialog.wasIn', { folder: folderName(place) })}</p>
                  {doubt ? <p className="text-xs text-accent-text">{t(doubt === 'several' ? 'misc.missingDialog.several' : 'misc.missingDialog.different')}</p> : null}
                </li>
              );
            })}
          </ul>
          <p className="text-xs text-muted-foreground">{t('misc.missingDialog.meanwhile')}</p>
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" onClick={onClose}>
              {t('misc.missingDialog.goOn')}
            </Button>
            {canRelink ? (
              <Button variant="primary" autoFocus disabled={busy} onClick={onRelink}>
                <FolderSearch /> {t('misc.missingDialog.search')}
              </Button>
            ) : null}
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
