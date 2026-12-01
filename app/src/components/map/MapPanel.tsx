import { ArrowDown, ArrowUp, Car, CircleDot, Footprints, MapPin, Plane, Plus, Ship, Trash2, TrainFront, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import type { MapSpec, MapStop, MapTransport } from 'muninn-renderer';
import { MapThumb } from '@/components/map/MapThumb';
import { Section, SecondsLock, Shell } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Tip } from '@/components/ui/tooltip';
import { mapClip, visibleSeconds } from '@/lib/edit';
import { rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Project } from '@/lib/types';
import { cn } from '@/lib/utils';

const TRANSPORTS: { value: MapTransport; label: string; icon: React.ReactNode }[] = [
  { value: 'car', label: 'Coche', icon: <Car /> },
  { value: 'plane', label: 'Avión', icon: <Plane /> },
  { value: 'train', label: 'Tren', icon: <TrainFront /> },
  { value: 'boat', label: 'Barco', icon: <Ship /> },
  { value: 'walk', label: 'A pie', icon: <Footprints /> },
  { value: 'dot', label: 'Punto', icon: <CircleDot /> },
];

export const MAP_STYLES: { value: 'classic' | 'dark' | 'vintage'; label: string }[] = [
  { value: 'classic', label: 'Clásico' },
  { value: 'dark', label: 'Oscuro' },
  { value: 'vintage', label: 'Papel antiguo' },
];

/** Editing of a map scene: which places, in what order, what travels, the look and the length. */
export function MapPanel({ session, clipId, onClose, onRemove }: { session: Session; clipId: string; onClose: () => void; onRemove: (ids: string[]) => void }): React.JSX.Element | null {
  const { project, edit } = session;
  const film = project.films[0]!;
  const clips = film.tracks.visual;
  const index = clips.findIndex((c) => c.id === clipId);
  const clip = clips[index];
  const spec = clip?.map;
  const [places, setPlaces] = useState<MapStop[]>([]);
  const stopsKey = clips.map((c) => `${c.id}:${c.place?.name ?? ''}`).join('|');
  useEffect(() => {
    let alive = true;
    void rpc<{ stops: MapStop[] }>('map.stops', { project }).promise.then((r) => alive && setPlaces(r.stops)).catch(() => undefined);
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [stopsKey]);
  if (!clip || !spec) {
    return null;
  }
  const change = (next: Partial<MapSpec>): void => {
    // A map the user changes is theirs: Muninn stops refreshing it with the film's places.
    edit((p: Project) => mapClip(p, clip.id, (c) => ({ ...c, map: { ...(c.map as MapSpec), ...next, auto: false } })), { kind: 'update' });
  };
  const stops = spec.stops;
  const setStops = (next: MapStop[]): void => change({ stops: next.map((s, i) => ({ ...s, id: `s${i + 1}` })) });
  const swap = (i: number, j: number): void => {
    if (j < 0 || j >= stops.length) {
      return;
    }
    const next = [...stops];
    [next[i], next[j]] = [next[j]!, next[i]!];
    setStops(next);
  };
  const addable = places.filter((p) => !stops.some((s) => Math.abs(s.lat - p.lat) < 0.2 && Math.abs(s.lon - p.lon) < 0.2));
  const visible = visibleSeconds(film, index);

  return (
    <Shell title="Mapa del viaje" subtitle={`Escena ${index + 1} de ${clips.length}`} onClose={onClose}>
      <div className="relative aspect-video w-full overflow-hidden rounded-xl bg-raised ring-1 ring-border">
        <MapThumb spec={spec} width={420} height={236} />
      </div>
      {film.map?.onlineTiles ? <p className="text-xs text-muted-foreground">Este mapa pide la zona a un servicio de mapas en internet. Lo puedes cambiar en Ajustes.</p> : null}

      <Section title="Lugares" hint="El recorrido va de uno a otro, en este orden.">
        <ol className="space-y-1">
          {stops.map((s, i) => (
            <li key={`${s.id}-${i}`} className="flex items-center gap-1.5 rounded-lg bg-raised/60 py-1 pl-2.5 pr-1">
              <span className="grid size-5 shrink-0 place-items-center rounded-full bg-accent text-[11px] font-semibold text-accent-foreground tabular">{i + 1}</span>
              <Input className="h-8 min-w-0 flex-1 border-transparent bg-transparent px-1.5" defaultValue={s.label} aria-label={`Nombre del lugar ${i + 1}`} onBlur={(e) => e.target.value !== s.label && setStops(stops.map((x, k) => (k === i ? { ...x, label: e.target.value } : x)))} />
              <Button variant="ghost" size="icon" className="size-8" disabled={i === 0} onClick={() => swap(i, i - 1)} aria-label="Subir"><ArrowUp /></Button>
              <Button variant="ghost" size="icon" className="size-8" disabled={i === stops.length - 1} onClick={() => swap(i, i + 1)} aria-label="Bajar"><ArrowDown /></Button>
              <Button variant="ghost" size="icon" className="size-8" disabled={stops.length <= 2} onClick={() => setStops(stops.filter((_, k) => k !== i))} aria-label="Quitar el lugar"><X /></Button>
            </li>
          ))}
        </ol>
        {addable.length > 0 ? (
          <div className="space-y-1.5 pt-1">
            <p className="text-xs text-muted-foreground">Otros lugares de tus fotos</p>
            <div className="flex flex-wrap gap-1.5">
              {addable.map((p) => (
                <button key={`${p.lat}-${p.lon}`} type="button" onClick={() => setStops([...stops, p])} className="flex h-8 items-center gap-1.5 rounded-full border border-border px-3 text-sm transition-colors hover:border-accent hover:text-accent-text">
                  <Plus className="size-3.5" /> {p.label}
                </button>
              ))}
            </div>
          </div>
        ) : null}
      </Section>

      <Section title="Quién viaja">
        <div className="grid grid-cols-3 gap-1.5">
          {TRANSPORTS.map((t) => (
            <Tip key={t.value} label={t.label}>
              <button
                type="button"
                aria-pressed={spec.transport === t.value}
                aria-label={t.label}
                onClick={() => change({ transport: t.value })}
                className={cn('flex h-10 items-center justify-center gap-1.5 rounded-lg border text-sm transition-colors [&_svg]:size-4', spec.transport === t.value ? 'border-accent bg-accent/10 text-foreground' : 'border-border text-muted-foreground hover:bg-raised hover:text-foreground')}
              >
                {t.icon}
                {t.label}
              </button>
            </Tip>
          ))}
        </div>
      </Section>

      <Section title="Aspecto">
        <Segmented label="Aspecto del mapa" className="w-full [&>button]:flex-1 [&>button]:whitespace-nowrap [&>button]:px-1.5 [&>button]:text-[13px]" value={spec.style} onChange={(v) => change({ style: v })} options={MAP_STYLES} />
        <Input className="w-full" defaultValue={spec.title ?? ''} placeholder="Título (opcional)" aria-label="Título del mapa" onBlur={(e) => (e.target.value.trim() || null) !== (spec.title ?? null) && change({ title: e.target.value.trim() || null })} />
      </Section>

      <Section title="Cuánto dura">
        <SecondsLock
          label="Duración"
          value={visible}
          locked={!!clip.durationLocked}
          min={4}
          max={25}
          step={0.5}
          onCommit={(s) => edit((p) => mapClip(p, clip.id, (c) => ({ ...c, durationLocked: true })), { kind: 'update', options: { durations: { [clip.id]: s } } })}
          onUnlock={() => edit((p) => mapClip(p, clip.id, (c) => ({ ...c, durationLocked: false })), { kind: 'update', options: { durations: { [clip.id]: null } } })}
        />
      </Section>

      <Button variant="danger" className="w-full" onClick={() => onRemove([clip.id])}>
        <Trash2 /> Quitar el mapa
      </Button>
      <p className="flex items-center gap-1.5 text-xs text-muted-foreground">
        <MapPin className="size-3.5 shrink-0" /> El mapa se dibuja en tu equipo; las coordenadas de tus fotos no salen de aquí.
      </p>
    </Shell>
  );
}
