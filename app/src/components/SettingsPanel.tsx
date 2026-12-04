import * as React from 'react';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { Button } from '@/components/ui/button';
import { TRANSITION_FAMILIES, transitionLabel } from '@/lib/edit';
import { prefState, togglePref, useTransitionPrefs, type PrefState } from '@/lib/transitionPrefs';
import type { Style, TimeSetting } from '@/lib/types';
import { X } from 'lucide-react';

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

/** One-line summary for the fold title. */
export function transitionPrefsSummary(favourite: number, banned: number): string {
  if (favourite + banned === 0) {
    return 'Sin preferencias';
  }
  const parts = [favourite > 0 ? `${favourite} ${favourite === 1 ? 'favorita' : 'favoritas'}` : '', banned > 0 ? `${banned} ${banned === 1 ? 'prohibida' : 'prohibidas'}` : ''];
  return parts.filter(Boolean).join(' · ');
}

/** Global (all projects) favourite and banned transitions for the automatic pick, by family; single ones are listed below. */
export function TransitionPrefsSection(): React.JSX.Element {
  const [prefs, setPrefs] = useTransitionPrefs();
  const setFamily = (family: string, to: PrefState): void => {
    let next = { favourite: prefs.favourite.filter((k) => k !== family), banned: prefs.banned.filter((k) => k !== family) };
    if (to !== 'none') {
      next = togglePref(next, family, to);
    }
    setPrefs(next);
  };
  const singles = [...prefs.favourite.map((k) => ({ k, kind: 'favourite' as const })), ...prefs.banned.map((k) => ({ k, kind: 'banned' as const }))].filter((x) => !(TRANSITION_FAMILIES as readonly string[]).includes(x.k));
  const empty = prefs.favourite.length === 0 && prefs.banned.length === 0;
  return (
    <div className="space-y-2" data-testid="transition-prefs">
      <p className="text-xs text-muted-foreground">Vale para todos los proyectos. Las favoritas salen más a menudo; las prohibidas no salen solas, pero puedes ponerlas a mano.</p>
      <div className="space-y-1.5">
        {TRANSITION_FAMILIES.map((family) => (
          <div key={family} className="flex items-center justify-between gap-3">
            <span className="min-w-0 truncate text-[13px]">{family}</span>
            <Segmented
              label={`Transiciones al azar: ${family}`}
              className="shrink-0 [&>button]:px-1.5 [&>button]:text-xs"
              value={prefState(prefs, family)}
              onChange={(v) => setFamily(family, v as PrefState)}
              options={[
                { value: 'none', label: 'Normal' },
                { value: 'favourite', label: 'Favorita' },
                { value: 'banned', label: 'Prohibida' },
              ]}
            />
          </div>
        ))}
      </div>
      <Button variant="secondary" className="w-full" disabled={empty} onClick={() => setPrefs({ favourite: [], banned: [] })}>
        Restablecer
      </Button>
      {singles.length > 0 ? (
        <ul className="flex flex-wrap gap-1.5 pt-1" aria-label="Transiciones sueltas">
          {singles.map(({ k, kind }) => (
            <li key={`${kind}-${k}`} className="inline-flex h-8 items-center gap-1 rounded-full border border-border pl-3 pr-1 text-xs">
              {kind === 'favourite' ? 'Favorita' : 'Prohibida'}: {transitionLabel(k)}
              <button type="button" aria-label={`Quitar ${transitionLabel(k)}`} onClick={() => setPrefs(togglePref(prefs, k, kind))} className="grid size-6 place-items-center rounded-full text-muted-foreground hover:text-foreground">
                <X className="size-3.5" aria-hidden />
              </button>
            </li>
          ))}
        </ul>
      ) : null}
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
