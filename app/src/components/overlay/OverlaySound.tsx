import { Volume2, VolumeX } from 'lucide-react';
import * as React from 'react';
import { Section } from '@/components/inspector/parts';
import { SelectRow, SliderRow } from '@/components/text/TextPanel';
import { Switch } from '@/components/ui/switch';
import { useT } from '@/lib/i18n';
import type { OverlayItem } from '@/lib/overlay';

/** The own sound of a video laid on the film: on or off, how loud, and which track of the mix it joins. */
export function OverlaySound({ item, hasEffects, onChange }: { item: OverlayItem; hasEffects: boolean; onChange: (change: Partial<OverlayItem>) => void }): React.JSX.Element {
  const { t, f } = useT();
  if (!item.hasAudio) {
    return (
      <Section title={t('overlay.sound.title')}>
        <p className="flex items-center gap-2 text-sm text-muted-foreground">
          <VolumeX className="size-4 shrink-0" /> {t('overlay.sound.none')}
        </p>
      </Section>
    );
  }
  const volume = item.volume ?? 1;
  const on = volume > 0;
  return (
    <Section title={t('overlay.sound.title')} hint={on ? t('overlay.sound.hintOn') : t('overlay.sound.hintOff')}>
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="flex items-center gap-2 text-sm font-medium">
          {on ? <Volume2 className="size-4 text-accent-text" /> : <VolumeX className="size-4 text-muted-foreground" />}
          {t('overlay.sound.listen')}
        </span>
        <Switch checked={on} onCheckedChange={(next) => onChange({ volume: next ? 1 : 0 })} aria-label={t('overlay.sound.listen')} />
      </label>
      {on ? (
        <>
          <SliderRow label={t('overlay.sound.volume')} value={volume} min={0.05} max={1.5} step={0.05} format={(v) => f.percent(v)} onCommit={(v) => onChange({ volume: v })} />
          {hasEffects ? (
            <SelectRow
              label={t('overlay.sound.goesTo')}
              value={item.audioTrack ?? 'original'}
              options={[
                ['original', t('overlay.sound.trackOriginal')],
                ['effects', t('overlay.sound.trackEffects')],
              ]}
              onChange={(v) => onChange({ audioTrack: v as 'original' | 'effects' })}
            />
          ) : null}
        </>
      ) : null}
    </Section>
  );
}
