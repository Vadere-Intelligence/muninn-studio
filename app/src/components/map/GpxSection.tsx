import { Route, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Switch } from '@/components/ui/switch';
import { mapClip } from '@/lib/edit';
import { friendlyError } from '@/lib/errors';
import { rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Clip, ProjectReply } from '@/lib/types';
import { cn } from '@/lib/utils';

interface GpxReply extends ProjectReply {
  summary: { name: string | null; points: number; km: number; hasTimes: boolean; placed: number; timed: number };
}

const km = (n: number): string => n.toLocaleString('es-ES', { maximumFractionDigits: 1 });

/** Loads a GPX track: the map follows the real route and the photos without GPS are placed on it by the time they were taken. */
export function GpxSection({ session }: { session: Session }): React.JSX.Element {
  const { project, adopt, current } = session;
  const film = project.films[0]!;
  const track = film.map?.track ?? null;
  const [busy, setBusy] = useState(false);

  const load = async (): Promise<void> => {
    const path = await window.muninn.pickGpx();
    if (!path) {
      return;
    }
    setBusy(true);
    try {
      const base = current();
      const reply = await rpc<GpxReply>('gpx.import', { project: base, path }).promise;
      adopt(reply.project, base);
      const s = reply.summary;
      const placed = s.placed > 0 ? ` Hemos colocado ${s.placed === 1 ? '1 foto' : `${s.placed} fotos`} sin GPS en el recorrido.` : '';
      toast.success(`Recorrido cargado: ${km(s.km)} km.${placed}`, { description: s.hasTimes ? undefined : 'Este GPX no trae horas: las fotos sin GPS no se pueden colocar.' });
    } catch (e) {
      toast.error('No se ha podido leer el GPX', { description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };

  const clear = async (): Promise<void> => {
    setBusy(true);
    try {
      const base = current();
      const reply = await rpc<ProjectReply>('gpx.clear', { project: base }).promise;
      adopt(reply.project, base);
    } catch (e) {
      toast.error('No se ha podido quitar el recorrido', { description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <Section title="Recorrido real (de tu reloj o del móvil)" hint="Dibuja por dónde fuisteis de verdad, en vez de líneas rectas, y coloca las fotos sin GPS por su hora.">
      {track && track.length > 1 ? (
        <div className="flex items-center gap-2 rounded-lg bg-raised/60 py-1.5 pl-3 pr-1.5">
          <Route className="size-4 shrink-0 text-accent-text" />
          <span className="min-w-0 flex-1 truncate text-sm">Recorrido cargado</span>
          <Button variant="ghost" disabled={busy} onClick={() => void load()}>
            Cambiar
          </Button>
          <Button variant="ghost" size="icon" className="size-8" disabled={busy} onClick={() => void clear()} aria-label="Quitar el recorrido">
            <Trash2 />
          </Button>
        </div>
      ) : (
        <Button variant="secondary" className="w-full" disabled={busy} onClick={() => void load()}>
          <Route /> {busy ? 'Leyendo el recorrido…' : 'Cargar un recorrido (GPX)…'}
        </Button>
      )}
    </Section>
  );
}

const CORNERS: { id: 'tl' | 'tr' | 'bl' | 'br'; label: string; at: string }[] = [
  { id: 'tl', label: 'Arriba a la izquierda', at: 'left-1.5 top-1.5' },
  { id: 'tr', label: 'Arriba a la derecha', at: 'right-1.5 top-1.5' },
  { id: 'bl', label: 'Abajo a la izquierda', at: 'bottom-1.5 left-1.5' },
  { id: 'br', label: 'Abajo a la derecha', at: 'bottom-1.5 right-1.5' },
];

/** The small map in a corner of a photo or video that shows where on the track it was taken. Only offered when a GPX is loaded. */
export function MiniMapSection({ session, clipId }: { session: Session; clipId: string }): React.JSX.Element | null {
  const { project, edit } = session;
  const film = project.films[0]!;
  const clip = film.tracks.visual.find((c) => c.id === clipId);
  if (!clip || clip.kind === 'map' || !film.map?.track || film.map.track.length < 2) {
    return null;
  }
  const corner = clip.miniMap?.corner ?? null;
  const set = (ids: string[], next: 'tl' | 'tr' | 'bl' | 'br' | null): void =>
    edit(
      (p) => ids.reduce((acc, id) => mapClip(acc, id, (c: Clip) => ({ ...c, miniMap: next ? { corner: next } : null })), p),
      { kind: 'none' },
    );
  const all = film.tracks.visual.filter((c) => c.kind !== 'map').map((c) => c.id);
  return (
    <Section title="Mini-mapa del recorrido" hint="Un mapa pequeño en una esquina con el punto donde se hizo esta escena.">
      <label className="flex items-center justify-between gap-4">
        <span className="text-sm">Ponerlo en esta escena</span>
        <Switch checked={corner !== null} onCheckedChange={(on) => set([clipId], on ? 'br' : null)} aria-label="Mini-mapa del recorrido" />
      </label>
      {corner ? (
        <>
          <div className="relative aspect-video w-full rounded-lg border border-border bg-raised" role="radiogroup" aria-label="Esquina del mini-mapa">
            {CORNERS.map((c) => (
              <button
                key={c.id}
                type="button"
                role="radio"
                aria-checked={corner === c.id}
                aria-label={c.label}
                title={c.label}
                onClick={() => set([clipId], c.id)}
                className={cn('absolute h-7 w-9 rounded-md border transition-colors', c.at, corner === c.id ? 'border-accent bg-accent' : 'border-border bg-surface hover:border-accent')}
              />
            ))}
          </div>
          <Button variant="ghost" className="w-full" onClick={() => set(all, corner)}>
            Ponerlo en todas las escenas
          </Button>
        </>
      ) : null}
    </Section>
  );
}
