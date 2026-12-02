import { Volume2, VolumeX } from 'lucide-react';
import * as React from 'react';
import { Section } from '@/components/inspector/parts';
import { SelectRow, SliderRow } from '@/components/text/TextPanel';
import { Switch } from '@/components/ui/switch';
import type { OverlayItem } from '@/lib/overlay';

/** The own sound of a video laid on the film: on or off, how loud, and which track of the mix it joins. */
export function OverlaySound({ item, hasEffects, onChange }: { item: OverlayItem; hasEffects: boolean; onChange: (change: Partial<OverlayItem>) => void }): React.JSX.Element {
  if (!item.hasAudio) {
    return (
      <Section title="Sonido">
        <p className="flex items-center gap-2 text-sm text-muted-foreground">
          <VolumeX className="size-4 shrink-0" /> Este vídeo no tiene sonido.
        </p>
      </Section>
    );
  }
  const volume = item.volume ?? 1;
  const on = volume > 0;
  return (
    <Section title="Sonido" hint={on ? 'Suena con la película y la música baja mientras habla.' : 'Ahora va sin sonido.'}>
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="flex items-center gap-2 text-sm font-medium">
          {on ? <Volume2 className="size-4 text-accent-text" /> : <VolumeX className="size-4 text-muted-foreground" />}
          Oír el sonido de este vídeo
        </span>
        <Switch checked={on} onCheckedChange={(next) => onChange({ volume: next ? 1 : 0 })} aria-label="Oír el sonido de este vídeo" />
      </label>
      {on ? (
        <>
          <SliderRow label="Volumen" value={volume} min={0.05} max={1.5} step={0.05} format={(v) => `${Math.round(v * 100)} %`} onCommit={(v) => onChange({ volume: v })} />
          {hasEffects ? (
            <SelectRow
              label="Va a"
              value={item.audioTrack ?? 'original'}
              options={[
                ['original', 'Sonido de los vídeos'],
                ['effects', 'Sonidos'],
              ]}
              onChange={(v) => onChange({ audioTrack: v as 'original' | 'effects' })}
            />
          ) : null}
        </>
      ) : null}
    </Section>
  );
}
