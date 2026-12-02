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

/** Joins photos that overlap (several shots of one view, left to right) into one wide panorama that pans across the screen. */
export async function joinPanorama(session: Session, clipIds: string[]): Promise<boolean> {
  const t = toast.loading('Uniendo las fotos…', { description: 'Puede tardar unos segundos.' });
  try {
    const base = session.current();
    const reply = await rpc<ProjectReply>('pano.stitch', { project: base, clipIds }).promise;
    session.adopt(reply.project, base);
    toast.success('Panorámica lista', { id: t, description: 'Las fotos originales están en «Lo que quedó fuera».', action: { label: 'Deshacer', onClick: session.undoAction() } });
    return true;
  } catch (e) {
    toast.error('No se han podido unir', { id: t, description: friendlyError(e) });
    return false;
  }
}

export function JoinPanorama({ session, ids }: { session: Session; ids: string[] }): React.JSX.Element | null {
  const clips = session.project.films[0]?.tracks.visual ?? [];
  const photos = clips.filter((c) => ids.includes(c.id) && c.kind === 'photo');
  const [busy, setBusy] = useState(false);
  if (photos.length < 2) {
    return null;
  }
  return (
    <Section title="Panorámica" hint="Si son varias fotos de la misma vista, Muninn las une en una sola, ancha, y la recorre despacio.">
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
        <GalleryHorizontal /> Unir {photos.length} fotos en panorámica
      </Button>
    </Section>
  );
}
