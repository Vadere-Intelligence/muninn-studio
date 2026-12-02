import * as React from 'react';
import { Section } from '@/components/inspector/parts';
import { Segmented } from '@/components/ui/segmented';
import { isProjected, isWidePhoto, panoramaOf, setPanorama, type PanoramaMode } from '@/lib/panorama';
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
    { value: 'pan', label: ratio > 1.88 && ratio < 2.12 ? 'Recorrer' : 'Recorrerla' },
    { value: 'off', label: 'Entera' },
  ];
  // A 2:1 picture may be a 360 degree one: it can be swept with a tighter window, or shown as a tiny planet.
  const equirect = ratio > 1.88 && ratio < 2.12;
  if (equirect) {
    options.splice(1, 0, { value: 'sweep', label: '360°' });
    options.splice(2, 0, { value: 'planet', label: 'Planeta' });
  }
  const projected = isProjected(mode);
  const reverse = clip.kenBurns ? clip.kenBurns.from.x > clip.kenBurns.to.x : false;
  const hint = mode === 'off' ? 'Se ve entera, con franjas arriba y abajo.' : projected ? 'La foto 360° se ve como un planetita que gira.' : 'La cámara recorre la foto de un lado a otro, sin recortar ni dejar franjas.';
  return (
    <Section title="Foto panorámica" hint={hint}>
      <Segmented label="Cómo se ve la panorámica" className="w-full [&>button]:flex-1" value={projected ? 'planet' : mode} onChange={(m) => session.edit((p) => setPanorama(p, clip.id, m, reverse), { kind: 'update' })} options={options} />
      {projected ? (
        <Segmented
          label="Cómo se mueve el planeta"
          className="w-full [&>button]:flex-1"
          value={mode}
          onChange={(m) => session.edit((p) => setPanorama(p, clip.id, m, false), { kind: 'update' })}
          options={[
            { value: 'planet', label: 'Girando' },
            { value: 'unfold', label: 'Se abre' },
          ]}
        />
      ) : null}
      {mode !== 'off' && !projected ? (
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
