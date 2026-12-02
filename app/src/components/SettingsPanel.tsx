import { ChevronDown } from 'lucide-react';
import * as React from 'react';
import { Collapsible } from 'radix-ui';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { useAudioTools } from '@/components/audio/useVoices';
import { pickWhisperModel, useWhisperModel } from '@/lib/prefs';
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
  soft: 'Transiciones largas y calmadas. Ideal para recuerdos y música tranquila.',
  travel: 'Ritmo medio, con más variedad. Para viajes y escapadas.',
  energetic: 'Cortes rápidos al compás de la música. Para fiestas y deporte.',
};

function TimeField({ label, value, onChange, hint }: { label: string; value: TimeSetting; onChange: (v: TimeSetting) => void; hint: string }): React.JSX.Element {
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
      <p className="text-xs text-muted-foreground">{hint}</p>
    </div>
  );
}

export function SettingsPanel({ value, onChange, themeName }: { value: Settings; onChange: (s: Settings) => void; themeName?: string | null }): React.JSX.Element {
  const set = <K extends keyof Settings>(k: K, v: Settings[K]): void => onChange({ ...value, [k]: v });
  const tools = useAudioTools();
  const [wanted, setWanted] = useWhisperModel();
  const installed = tools?.subtitles.models ?? [];
  const quality = installed.filter((m) => m === 'small' || m === 'medium');
  return (
    <div className="w-[min(460px,calc(100vw-64px))] space-y-6">
      <div className="space-y-2">
        <div className="text-sm font-medium">Ritmo</div>
        <div className={themeName ? 'pointer-events-none opacity-45' : undefined} aria-disabled={themeName ? true : undefined}>
        <Segmented
          label="Estilo"
          value={value.style}
          onChange={(v) => set('style', v)}
          options={[
            { value: 'soft', label: 'Suave' },
            { value: 'travel', label: 'Viaje' },
            { value: 'energetic', label: 'Enérgico' },
          ]}
        />
        </div>
        <p className="text-xs text-muted-foreground">{themeName ? `Lo decide el estilo «${themeName}».` : STYLE_HINT[value.style]}</p>
      </div>
      <TimeField label="Tiempo por foto" value={value.photoSeconds} onChange={(v) => set('photoSeconds', v)} hint="En automático, las fotos se ajustan al ritmo de la música." />
      <TimeField label="Duración de las transiciones" value={value.transitionSeconds} onChange={(v) => set('transitionSeconds', v)} hint="Con 0 segundos, la película pasa de una foto a otra con un corte seco." />
      <label className="flex items-center justify-between gap-4">
        <span>
          <span className="block text-sm font-medium">Portada con el lugar y la fecha</span>
          <span className="block text-xs text-muted-foreground">Se saca de los datos de tus fotos, sin conexión a internet.</span>
        </span>
        <Switch checked={value.intro} onCheckedChange={(v) => set('intro', v)} aria-label="Portada con el lugar y la fecha" />
      </label>
      <Collapsible.Root>
        <Collapsible.Trigger className="group flex h-9 items-center gap-2 rounded-lg text-sm text-muted-foreground hover:text-foreground">
          Más opciones
          <ChevronDown className="size-4 transition-transform group-data-[state=open]:rotate-180" />
        </Collapsible.Trigger>
        <Collapsible.Content className="space-y-5 pt-3">
          {quality.length > 1 ? (
            <div className="space-y-2">
              <div className="text-sm font-medium">Calidad de los subtítulos</div>
              <Segmented
                label="Calidad de los subtítulos"
                value={pickWhisperModel(wanted, installed)}
                onChange={setWanted}
                options={quality.map((m) => ({ value: m, label: m === 'small' ? 'Rápida' : 'Mejor' }))}
              />
              <p className="text-xs text-muted-foreground">{tools?.subtitles.gpu ? 'Se escuchan con la tarjeta gráfica: la mejor tarda poco más.' : 'La mejor entiende más palabras, pero tarda bastante más.'}</p>
            </div>
          ) : null}
          <label className="flex items-center justify-between gap-4">
            <span>
              <span className="block text-sm font-medium">Número de variación</span>
              <span className="block text-xs text-muted-foreground">Con el mismo número sale siempre la misma película.</span>
            </span>
            <Input type="number" min={0} step={1} value={value.seed} aria-label="Número de variación" onChange={(e) => set('seed', Math.max(0, Math.floor(Number(e.target.value) || 0)))} />
          </label>
        </Collapsible.Content>
      </Collapsible.Root>
    </div>
  );
}
