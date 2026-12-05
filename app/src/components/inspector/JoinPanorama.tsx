import { GalleryHorizontal } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { friendlyError } from '@/lib/errors';
import { rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { ProjectReply } from '@/lib/types';
import { t, useT } from '@/lib/i18n';

/** Joins photos that overlap (several shots of one view, left to right) into one wide panorama that pans across the screen. */
export async function joinPanorama(session: Session, clipIds: string[]): Promise<boolean> {
  const tid = toast.loading(t('inspector.join.joining'), { description: t('inspector.join.joiningHint') });
  try {
    const base = session.current();
    const reply = await rpc<ProjectReply>('pano.stitch', { project: base, clipIds }).promise;
    session.adopt(reply.project, base);
    toast.success(t('inspector.join.ready'), { id: tid, description: t('inspector.join.readyHint'), action: { label: t('common.undo'), onClick: session.undoAction() } });
    return true;
  } catch (e) {
    toast.error(t('inspector.join.failed'), { id: tid, description: friendlyError(e) });
    return false;
  }
}

export function JoinPanorama({ session, ids }: { session: Session; ids: string[] }): React.JSX.Element | null {
  const { t } = useT();
  const clips = session.project.films[0]?.tracks.visual ?? [];
  const photos = clips.filter((c) => ids.includes(c.id) && c.kind === 'photo');
  const [busy, setBusy] = useState(false);
  if (photos.length < 2) {
    return null;
  }
  return (
    <Section title={t('inspector.join.title')} hint={t('inspector.join.hint')}>
      <Button
        variant="secondary"
        className="w-full"
        disabled={busy}
        data-testid="pano-join"
        onClick={() => {
          setBusy(true);
          void joinPanorama(session, photos.map((c) => c.id)).finally(() => setBusy(false));
        }}
      >
        <GalleryHorizontal /> {t('inspector.join.button', { count: photos.length })}
      </Button>
    </Section>
  );
}
