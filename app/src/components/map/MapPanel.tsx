import { ArrowDown, ArrowUp, ChevronDown, MapPin, Plus, Trash2, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { vehicleFor, type MapSpec, type MapStop, type MapTransport } from 'muninn-renderer';
import { GpxSection } from '@/components/map/GpxSection';
import { MapThumb } from '@/components/map/MapThumb';
import { VehicleColorPicker, VehicleIcon, VehicleTiles } from '@/components/map/VehicleIcon';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Section, SecondsLock, Shell } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { setMapSettings } from '@/lib/text';
import { mapClip, visibleSeconds } from '@/lib/edit';
import { rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Project } from '@/lib/types';
import { cn } from '@/lib/utils';

export const MAP_STYLES: { value: 'classic' | 'dark' | 'vintage'; label: string }[] = [
  { value: 'classic', label: 'Clásico' },
  { value: 'dark', label: 'Oscuro' },
  { value: 'vintage', label: 'Papel antiguo' },
];

/** The vehicle of one leg, between two places: shows it and opens the tiles to change it. */
function LegRow({ leg, vehicle, fallback, color, onPick }: { leg: number; vehicle: string | null; fallback: string; color: string | null; onPick: (v: string | null) => void }): React.JSX.Element {
  const shown = vehicle ?? fallback;
  const [open, setOpen] = useState(false);
  return (
    <li className="flex items-center pl-[18px]">
      <span className="mr-2 h-6 w-px bg-border" aria-hidden="true" />
      <Popover open={open} onOpenChange={setOpen}>
        <PopoverTrigger asChild>
          <button type="button" aria-label={`Vehículo del tramo ${leg + 1}: ${vehicleFor(shown).label}`} className={cn('flex h-8 items-center gap-2 rounded-full border px-2.5 text-xs transition-colors hover:border-accent', vehicle ? 'border-accent/60 text-foreground' : 'border-transparent text-muted-foreground')}>
            <VehicleIcon id={shown} color={color} className="h-4" />
            {vehicleFor(shown).label}
            <ChevronDown className="size-3 opacity-60" />
          </button>
        </PopoverTrigger>
        <PopoverContent side="left" className="w-[340px] p-4">
          <p className="mb-2 text-sm font-medium">Cómo hacen este tramo</p>
          <VehicleTiles
            value={vehicle}
            color={color}
            none="Como el resto"
            onPick={(v) => {
              onPick(v);
              setOpen(false);
            }}
          />
        </PopoverContent>
      </Popover>
    </li>
  );
}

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
  const legVehicles = (count: number): (string | null)[] | null => {
    const own = spec.vehicles ?? [];
    const list = Array.from({ length: Math.max(0, count - 1) }, (_, i) => own[i] ?? null);
    return list.some((v) => v) ? list : null;
  };
  const setStops = (next: MapStop[]): void => change({ stops: next.map((s, i) => ({ ...s, id: `s${i + 1}` })), vehicles: legVehicles(next.length) });
  const setLeg = (leg: number, vehicle: string | null): void => {
    const list = Array.from({ length: Math.max(0, stops.length - 1) }, (_, i) => spec.vehicles?.[i] ?? null);
    list[leg] = vehicle;
    change({ vehicles: list.some((v) => v) ? list : null });
  };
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
        <MapThumb spec={{ ...spec, track: spec.track ?? film.map?.track ?? null } as MapSpec} width={420} height={236} />
      </div>
      {film.map?.onlineTiles ? <p className="text-xs text-muted-foreground">Este mapa pide la zona a un servicio de mapas en internet. Lo puedes cambiar más abajo, en «Aspecto».</p> : null}

      <Section title="Lugares" hint="El recorrido va de uno a otro, en este orden.">
        <ol className="space-y-1">
          {stops.map((s, i) => (
            <React.Fragment key={`${s.id}-${i}`}>
              <li className="flex items-center gap-1.5 rounded-lg bg-raised/60 py-1 pl-2.5 pr-1">
                <span className="grid size-5 shrink-0 place-items-center rounded-full bg-accent text-[11px] font-semibold text-accent-foreground tabular">{i + 1}</span>
                <Input className="h-8 min-w-0 flex-1 border-transparent bg-transparent px-1.5" defaultValue={s.label} aria-label={`Nombre del lugar ${i + 1}`} onBlur={(e) => e.target.value !== s.label && setStops(stops.map((x, k) => (k === i ? { ...x, label: e.target.value } : x)))} />
                <Button variant="ghost" size="icon" className="size-8" disabled={i === 0} onClick={() => swap(i, i - 1)} aria-label="Subir"><ArrowUp /></Button>
                <Button variant="ghost" size="icon" className="size-8" disabled={i === stops.length - 1} onClick={() => swap(i, i + 1)} aria-label="Bajar"><ArrowDown /></Button>
                <Button variant="ghost" size="icon" className="size-8" disabled={stops.length <= 2} onClick={() => setStops(stops.filter((_, k) => k !== i))} aria-label="Quitar el lugar"><X /></Button>
              </li>
              {i < stops.length - 1 ? <LegRow leg={i} vehicle={spec.vehicles?.[i] ?? null} fallback={spec.transport} color={spec.color ?? null} onPick={(v) => setLeg(i, v)} /> : null}
            </React.Fragment>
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

      <Section title="Cómo viajáis" hint="Elige el vehículo de todo el viaje. Para un tramo distinto, usa el vehículo que hay entre dos lugares.">
        <VehicleTiles columns={3} value={spec.transport} color={spec.color ?? null} onPick={(id) => id && change({ transport: id as MapTransport })} />
        <div className="space-y-1.5 pt-1">
          <p className="text-xs text-muted-foreground">Color del vehículo</p>
          <VehicleColorPicker value={spec.color ?? null} onChange={(hex) => change({ color: hex })} />
        </div>
      </Section>

      <Section title="Título" hint="Se escribe sobre el mapa. Puedes dejarlo vacío.">
        <Input className="w-full" defaultValue={spec.title ?? ''} placeholder="Por ejemplo, De Gijón a Lisboa" aria-label="Título del mapa" onBlur={(e) => (e.target.value.trim() || null) !== (spec.title ?? null) && change({ title: e.target.value.trim() || null })} />
      </Section>

      <GpxSection session={session} />

      <Section title="Aspecto">
        <Segmented label="Aspecto del mapa" className="w-full [&>button]:flex-1 [&>button]:whitespace-nowrap [&>button]:px-1.5 [&>button]:text-[13px]" value={spec.style} onChange={(v) => change({ style: v })} options={MAP_STYLES} />
        <label className="flex min-h-10 items-center justify-between gap-4">
          <span>
            <span className="block text-sm">Mapa detallado con internet</span>
            <span className="block text-xs text-muted-foreground">Pide la zona del mapa (no tus fotos) a un servicio en línea. Apagado, no sale nada de tu equipo.</span>
          </span>
          <Switch checked={film.map?.onlineTiles ?? false} onCheckedChange={(on) => edit((p) => setMapSettings(p, { onlineTiles: on }), { kind: 'update' })} aria-label="Mapa detallado con internet" />
        </label>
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
