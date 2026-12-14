import { History } from 'lucide-react';
import * as React from 'react';
import type { Session } from '@/lib/session';
import { useT } from '@/lib/i18n';

/**
 * The «Historial» tab of the big photo editor. The retouch history of a photo (steps, going back to one, removing one) is built in its
 * own component (lot C, `RetouchHistory`); this is where it is mounted: replace the placeholder below with it, giving it these props.
 */
export function PhotoHistorySlot({ session, clipId }: { session: Session; clipId: string }): React.JSX.Element {
  const { t } = useT();
  void session;
  return (
    <div className="flex flex-col items-center gap-3 rounded-xl border border-dashed border-border p-6 text-center text-sm text-muted-foreground" data-testid="photo-history-slot" data-clip={clipId}>
      <History className="size-6" />
      <p>{t('editor.photo.historySoon')}</p>
    </div>
  );
}
