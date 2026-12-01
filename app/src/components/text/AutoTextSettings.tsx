import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Section } from '@/components/inspector/parts';
import { GpxSection } from '@/components/map/GpxSection';
import { MAP_STYLES } from '@/components/map/MapPanel';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import type { Session } from '@/lib/session';
import { setAutoText, setMapSettings, TEMPLATES } from '@/lib/text';

const CAPTION_TEMPLATES = TEMPLATES.filter((t) => t.kind === 'lower-third' || t.kind === 'caption');
const CREDIT_TEMPLATES = TEMPLATES.filter((t) => t.kind === 'credits');

/** Lines of the credits, written by hand; saved a moment after typing stops. */
function CreditLines({ value, onCommit }: { value: string[]; onCommit: (lines: string[]) => void }): React.JSX.Element {
  const [draft, setDraft] = useState(value.join('\n'));
  const timer = useRef<number | undefined>(undefined);
  const latest = useRef(draft);
  latest.current = draft;
  useEffect(() => () => window.clearTimeout(timer.current), []);
  const commit = (): void => {
    window.clearTimeout(timer.current);
    const lines = latest.current.split('\n');
    if (lines.join('\n') !== value.join('\n')) {
      onCommit(lines);
    }
  };
  return (
    <textarea
      rows={3}
      value={draft}
      aria-label="Tus líneas de los créditos"
      placeholder={'Gracias a todos\nFotos: Marta y Luis'}
      onChange={(e) => {
        setDraft(e.target.value);
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(commit, 900);
      }}
      onBlur={commit}
      className="w-full resize-y select-text rounded-lg border border-border bg-raised px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground"
    />
  );
}

function Select({ label, value, options, onChange }: { label: string; value: string; options: { id: string; name: string }[]; onChange: (v: string) => void }): React.JSX.Element {
  return (
    <label className="flex items-center justify-between gap-3">
      <span className="text-sm">{label}</span>
      <select value={value} onChange={(e) => onChange(e.target.value)} aria-label={label} className="h-10 min-w-0 max-w-[190px] flex-1 rounded-lg border border-border bg-raised px-3 text-sm text-foreground">
        {options.map((o) => (
          <option key={o.id} value={o.id}>
            {o.name}
          </option>
        ))}
      </select>
    </label>
  );
}

/** Settings for the text Muninn writes by itself and for the travel map. */
export function AutoTextSettings({ session }: { session: Session }): React.JSX.Element {
  const { project, edit } = session;
  const film = project.films[0]!;
  const auto = film.autoText ?? { chapterCaptions: false, captionTemplate: 'lower-third-classic', credits: { enabled: false, template: 'credits-end', closing: 'Fin', showMusic: true, lines: [], duration: 0 } };
  const map = film.map ?? { mode: 'off', style: 'classic', transport: 'car', onlineTiles: false };
  const placed = film.tracks.visual.filter((c) => c.place?.name).length;
  const hasMap = film.tracks.visual.some((c) => c.kind === 'map');
  const apply = (change: Parameters<typeof setAutoText>[1]): void => edit((p) => setAutoText(p, change), { kind: 'update' });
  const applyMap = (change: Parameters<typeof setMapSettings>[1]): void => edit((p) => setMapSettings(p, change), { kind: 'update' });

  return (
    <div className="space-y-6 border-t border-border pt-5">
      <Section title="Rótulos y créditos" hint="Texto que Muninn escribe solo. Luego lo puedes cambiar en la imagen.">
        <label className="flex items-center justify-between gap-4">
          <span className="text-sm font-medium">Lugar y fecha en cada capítulo</span>
          <Switch checked={auto.chapterCaptions} onCheckedChange={(on) => apply({ chapterCaptions: on })} aria-label="Lugar y fecha en cada capítulo" />
        </label>
        {auto.chapterCaptions ? (
          <>
            <Select label="Estilo del rótulo" value={auto.captionTemplate} options={CAPTION_TEMPLATES.map((t) => ({ id: t.id, name: t.name }))} onChange={(v) => apply({ captionTemplate: v })} />
            {!film.textItems?.some((t) => t.auto === 'chapter-caption') ? <p className="text-xs text-muted-foreground">Las fotos de los capítulos no traen ni lugar ni fecha, así que no hay nada que poner.</p> : placed === 0 ? <p className="text-xs text-muted-foreground">Tus fotos no traen el lugar donde se hicieron, así que solo saldrá la fecha.</p> : null}
          </>
        ) : null}
        <label className="flex items-center justify-between gap-4">
          <span className="text-sm font-medium">Créditos al final</span>
          <Switch checked={auto.credits.enabled} onCheckedChange={(on) => apply({ credits: { ...auto.credits, enabled: on } })} aria-label="Créditos al final" />
        </label>
        {auto.credits.enabled ? (
          <div className="space-y-3">
            <Select label="Estilo" value={auto.credits.template} options={CREDIT_TEMPLATES.map((t) => ({ id: t.id, name: t.name }))} onChange={(v) => apply({ credits: { ...auto.credits, template: v } })} />
            <Input className="w-full" defaultValue={auto.credits.closing} placeholder="Fin" aria-label="Palabra final" onBlur={(e) => e.target.value !== auto.credits.closing && apply({ credits: { ...auto.credits, closing: e.target.value } })} />
            <label className="flex items-center justify-between gap-4">
              <span className="text-sm">Poner la música (con sus datos)</span>
              <Switch checked={auto.credits.showMusic} onCheckedChange={(on) => apply({ credits: { ...auto.credits, showMusic: on } })} aria-label="Poner la música" />
            </label>
            <CreditLines value={auto.credits.lines} onCommit={(lines) => apply({ credits: { ...auto.credits, lines } })} />
          </div>
        ) : null}
      </Section>

      <Section title="Mapa del viaje" hint="Una escena con la ruta entre los lugares de tus fotos. Se dibuja en tu equipo.">
        <Segmented
          label="Mapa del viaje"
          className="w-full [&>button]:flex-1"
          value={map.mode}
          onChange={(v) => applyMap({ mode: v })}
          options={[
            { value: 'off', label: 'Sin mapa' },
            { value: 'auto', label: 'Al empezar' },
          ]}
        />
        {map.mode === 'auto' && !hasMap ? <p className="text-xs text-muted-foreground">No hay dos lugares a más de 30 km, así que no hace falta mapa.</p> : null}
        <Select label="Aspecto" value={map.style} options={MAP_STYLES.map((s) => ({ id: s.value, name: s.label }))} onChange={(v) => applyMap({ style: v as typeof map.style })} />
        <label className="flex items-center justify-between gap-4">
          <span>
            <span className="block text-sm">Mapa detallado con internet</span>
            <span className="block text-xs text-muted-foreground">Pide la zona del mapa (no tus fotos) a un servicio de mapas en línea. Apagado, no sale nada de tu equipo.</span>
          </span>
          <Switch checked={map.onlineTiles} onCheckedChange={(on) => applyMap({ onlineTiles: on })} aria-label="Mapa detallado con internet" />
        </label>
      </Section>
      <GpxSection session={session} />
    </div>
  );
}
