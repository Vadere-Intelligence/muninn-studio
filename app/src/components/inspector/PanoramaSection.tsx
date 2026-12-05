import * as React from 'react';
import { Section } from '@/components/inspector/parts';
import { Segmented } from '@/components/ui/segmented';
import { isProjected, isWidePhoto, panoramaOf, setPanorama, type PanoramaMode } from '@/lib/panorama';
import type { Session } from '@/lib/session';
import type { Clip } from '@/lib/types';
import { useT } from '@/lib/i18n';

/** Panoramic photos: a slow pan across the whole picture instead of a small strip over a blurred copy. Only shown for wide photos. */
export function PanoramaSection({ session, clip }: { session: Session; clip: Clip }): React.JSX.Element | null {
  const { t } = useT();
  const mode = panoramaOf(clip);
  if (clip.kind !== 'photo' || (!isWidePhoto(clip.sourceWidth, clip.sourceHeight) && !clip.panorama)) {
    return null;
  }
  const ratio = clip.sourceWidth / Math.max(1, clip.sourceHeight);
  const options: { value: PanoramaMode; label: string }[] = [
    { value: 'pan', label: ratio > 1.88 && ratio < 2.12 ? t('inspector.pano.sweep') : t('inspector.pano.sweepIt') },
    { value: 'off', label: t('inspector.pano.whole') },
  ];
  // A 2:1 picture may be a 360 degree one: it can be swept with a tighter window, or shown as a tiny planet.
  const equirect = ratio > 1.88 && ratio < 2.12;
  if (equirect) {
    options.splice(1, 0, { value: 'sweep', label: t('inspector.pano.deg360') });
    options.splice(2, 0, { value: 'planet', label: t('inspector.pano.planet') });
  }
  const projected = isProjected(mode);
  const reverse = clip.kenBurns ? clip.kenBurns.from.x > clip.kenBurns.to.x : false;
  const hint = mode === 'off' ? t('inspector.pano.hintOff') : projected ? t('inspector.pano.hintPlanet') : t('inspector.pano.hintPan');
  return (
    <Section title={t('inspector.pano.title')} hint={hint}>
      <Segmented label={t('inspector.pano.how')} className="w-full [&>button]:flex-1" value={projected ? 'planet' : mode} onChange={(m) => session.edit((p) => setPanorama(p, clip.id, m, reverse), { kind: 'update' })} options={options} />
      {projected ? (
        <Segmented
          label={t('inspector.pano.planetMove')}
          className="w-full [&>button]:flex-1"
          value={mode}
          onChange={(m) => session.edit((p) => setPanorama(p, clip.id, m, false), { kind: 'update' })}
          options={[
            { value: 'planet', label: t('inspector.pano.spinning') },
            { value: 'unfold', label: t('inspector.pano.unfolds') },
          ]}
        />
      ) : null}
      {mode !== 'off' && !projected ? (
        <Segmented
          label={t('inspector.pano.direction')}
          className="w-full [&>button]:flex-1"
          value={reverse ? 'rtl' : 'ltr'}
          onChange={(v) => session.edit((p) => setPanorama(p, clip.id, mode, v === 'rtl'), { kind: 'update' })}
          options={[
            { value: 'ltr', label: t('inspector.pano.ltr') },
            { value: 'rtl', label: t('inspector.pano.rtl') },
          ]}
        />
      ) : null}
    </Section>
  );
}
