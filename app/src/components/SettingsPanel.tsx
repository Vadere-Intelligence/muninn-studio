import * as React from 'react';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import type { Style, TimeSetting } from '@/lib/types';

export interface Settings {
  style: Style;
  photoSeconds: TimeSetting;
  transitionSeconds: TimeSetting;
  intro: boolean;
  seed: number;
  /** Film theme id (Viaje, Boda...), or null to let Muninn choose. */
  theme: string | null;
}

export const DEFAULT_SETTINGS: Settings = { style: 'soft', photoSeconds: 'auto', transitionSeconds: 'auto', intro: true, seed: 1, theme: null };

const STYLE_HINT: Record<Style, string> = {
  soft: 'Cambios lentos y suaves. Ideal para recuerdos y música tranquila.',
  travel: 'Ritmo medio y con variedad. Sirve para casi todo.',
  energetic: 'Cambios rápidos al compás de la música. Para fiestas y deporte.',
};

function TimeField({ label, value, onChange, hint }: { label: string; value: TimeSetting; onChange: (v: TimeSetting) => void; hint: string | null }): React.JSX.Element {
  const fixed = value !== 'auto';
  return (
    <div className="space-y-2">
      <div className="text-sm font-medium">{label}</div>
      <div className="flex items-center gap-3">
        <Segmented
          label={label}
          value={fixed ? 'fixed' : 'auto'}
          onChange={(v) => onChange(v === 'auto' ? 'auto' : fixed ? value : label.startsWith('Tiempo') ? 4 : 1.5)}
          options={[
            { value: 'auto', label: 'Automático' },
            { value: 'fixed', label: 'Fijo' },
          ]}
        />
        {fixed ? (
          <div className="flex items-center gap-2">
            <Input
              type="number"
              min={0}
              step={0.5}
              value={value}
              aria-label={`${label} (segundos)`}
              onChange={(e) => {
                const n = Number(e.target.value);
                onChange(Number.isFinite(n) && n >= 0 ? n : 0);
              }}
            />
            <span className="text-sm text-muted-foreground">segundos</span>
          </div>
        ) : null}
      </div>
      {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
    </div>
  );
}

export function SettingsPanel({ value, onChange, themeName }: { value: Settings; onChange: (s: Settings) => void; themeName?: string | null }): React.JSX.Element {
  const set = <K extends keyof Settings>(k: K, v: Settings[K]): void => onChange({ ...value, [k]: v });
  return (
    <div className="w-[min(460px,calc(100vw-64px))] space-y-5">
      <div className="space-y-2">
        <div className="text-sm font-medium">Ritmo</div>
        <div className={themeName ? 'pointer-events-none opacity-45' : undefined} aria-disabled={themeName ? true : undefined}>
        <Segmented
          label="Estilo"
          value={value.style}
          onChange={(v) => set('style', v)}
          options={[
            { value: 'soft', label: 'Tranquilo' },
            { value: 'travel', label: 'Normal' },
            { value: 'energetic', label: 'Animado' },
          ]}
        />
        </div>
        <p className="text-xs text-muted-foreground">{themeName ? `Lo decide el estilo «${themeName}».` : STYLE_HINT[value.style]}</p>
      </div>
      <TimeField label="Tiempo por foto" value={value.photoSeconds} onChange={(v) => set('photoSeconds', v)} hint={value.photoSeconds === 'auto' ? 'En automático, las fotos se ajustan al ritmo de la música.' : null} />
      <TimeField label="Duración de las transiciones" value={value.transitionSeconds} onChange={(v) => set('transitionSeconds', v)} hint={value.transitionSeconds === 0 ? 'Con 0 segundos, la película pasa de una foto a otra con un corte seco.' : value.transitionSeconds === 'auto' ? 'En automático, Muninn elige cómo pasar de una foto a otra.' : null} />
      <label className="flex items-center justify-between gap-4">
        <span>
          <span className="block text-sm font-medium">Portada con el lugar y la fecha</span>
          <span className="block text-xs text-muted-foreground">Se saca de los datos de tus fotos, sin conexión a internet.</span>
        </span>
        <Switch checked={value.intro} onCheckedChange={(v) => set('intro', v)} aria-label="Portada con el lugar y la fecha" />
      </label>
    </div>
  );
}
