import { BAND_IDS, BAND_LABELS, type HslMix, type Look, type PlanLut } from 'muninn-renderer';
import { Crosshair } from 'lucide-react';
import * as React from 'react';
import { useRef, useState } from 'react';
import { DevelopPicture, SliderRow, type PicturePhase, type PicturePoint } from '@/components/inspector/DevelopParts';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { useT } from '@/lib/i18n';
import { tDynamic } from '@/lib/i18n';
import { BAND_SWATCH, HSL_PROPS, setHslValue, targetedAdjust, type HslProp } from '@/lib/develop';

/**
 * Colour mixer: hue, saturation and luminance of eight colour bands. "Ajuste dirigido" shows the photo: press on a colour and drag up or down
 * to change the property of the band that colour belongs to (a colour between two bands moves both).
 */
export function HslPanel({ hsl, onLive, onCommit, thumb, luts, look, aspect }: { hsl: HslMix | null | undefined; onLive: (h: HslMix | null) => void; onCommit: (h: HslMix | null) => void; thumb: string | null; luts: Record<string, PlanLut> | null | undefined; look: Look | null; aspect: number }): React.JSX.Element {
  const { t } = useT();
  const [prop, setProp] = useState<HslProp>('h');
  const [target, setTarget] = useState(false);
  const start = useRef<{ y: number; hsl: HslMix | null; rgb: [number, number, number] } | null>(null);

  const pointer = (phase: PicturePhase, p: PicturePoint): void => {
    if (phase === 'down') {
      start.current = { y: p.y, hsl: hsl ?? null, rgb: p.rgb() };
      return;
    }
    const s = start.current;
    if (!s) {
      return;
    }
    // A drag over a third of the picture's height is the full range.
    const next = targetedAdjust(s.hsl, s.rgb, prop, ((s.y - p.y) / 0.33) * 1);
    if (phase === 'move') {
      onLive(next);
    } else {
      onCommit(next);
      start.current = null;
    }
  };

  return (
    <div className="space-y-3" data-testid="hsl-panel">
      <div className="flex items-center gap-2">
        <Segmented<HslProp> label={t('inspector.hsl.whatToChange')} value={prop} onChange={setProp} options={HSL_PROPS.map((p) => ({ value: p.id, label: p.label }))} className="min-w-0 flex-1" fill />
        <Button variant={target ? 'primary' : 'secondary'} size="icon" className="size-10 shrink-0" aria-pressed={target} aria-label={t('inspector.hsl.targeted')} title={t('inspector.hsl.targetedTip')} onClick={() => setTarget((on) => !on)} data-testid="hsl-target">
          <Crosshair />
        </Button>
      </div>
      {target && thumb ? (
        <div className="space-y-1.5">
          <DevelopPicture thumb={thumb} luts={luts} look={look} aspect={aspect} onPointer={pointer} className="cursor-crosshair" testId="hsl-picture" />
          <p className="text-xs text-muted-foreground">{t('inspector.hsl.targetedHint')}</p>
        </div>
      ) : null}
      {BAND_IDS.map((id) => (
        <SliderRow
          key={id}
          label={tDynamic(`inspector.hsl.band.${id}`, BAND_LABELS[id])}
          dot={BAND_SWATCH[id]}
          value={hsl?.[id]?.[prop] ?? 0}
          min={-1}
          max={1}
          step={0.01}
          onLive={(v) => onLive(setHslValue(hsl, id, prop, v))}
          onCommit={(v) => onCommit(setHslValue(hsl, id, prop, v))}
        />
      ))}
    </div>
  );
}
