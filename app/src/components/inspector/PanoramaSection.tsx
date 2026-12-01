import * as React from 'react';
import { Section } from '@/components/inspector/parts';
import { Segmented } from '@/components/ui/segmented';
import { isWidePhoto, panoramaOf, setPanorama, type PanoramaMode } from '@/lib/panorama';
import type { Session } from '@/lib/session';
import type { Clip } from '@/lib/types';

/** Panoramic photos: a slow pan across the whole picture instead of a small strip over a blurred copy. Only shown for wide photos. */
export function PanoramaSection({ session, clip }: { session: Session; clip: Clip }): React.JSX.Element | null {
  const mode = panoramaOf(clip);
  if (clip.kind !== 'photo' || (!isWidePhoto(clip.sourceWidth, clip.sourceHeight) && !clip.panorama)) {
    return null;
  }
  const ratio = clip.sourceWidth / Math.max(1, clip.sourceHeight);
  const options: { value: PanoramaMode; label: string }[] = [
    { value: 'pan', label: 'Recorrerla' },
    { value: 'off', label: 'Entera' },
  ];
  // A 2:1 picture may be a 360 degree one: it can be swept with a tighter window.
  if (ratio > 1.88 && ratio < 2.12) {
    options.splice(1, 0, { value: 'sweep', label: '360°' });
  }
  const reverse = clip.kenBurns ? clip.kenBurns.from.x > clip.kenBurns.to.x : false;
  return (
    <Section title="Foto panorámica" hint={mode === 'off' ? 'Se ve entera, con franjas arriba y abajo.' : 'La cámara recorre la foto de un lado a otro, sin recortar ni dejar franjas.'}>
      <Segmented label="Cómo se ve la panorámica" className="w-full [&>button]:flex-1" value={mode} onChange={(m) => session.edit((p) => setPanorama(p, clip.id, m, reverse), { kind: 'update' })} options={options} />
      {mode !== 'off' ? (
        <Segmented
          label="Sentido del recorrido"
          className="w-full [&>button]:flex-1"
          value={reverse ? 'rtl' : 'ltr'}
          onChange={(v) => session.edit((p) => setPanorama(p, clip.id, mode, v === 'rtl'), { kind: 'update' })}
          options={[
            { value: 'ltr', label: 'De izquierda a derecha' },
            { value: 'rtl', label: 'De derecha a izquierda' },
          ]}
        />
      ) : null}
    </Section>
  );
}
