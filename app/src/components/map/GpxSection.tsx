import { Route, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Switch } from '@/components/ui/switch';
import { mapClip } from '@/lib/edit';
import { toastError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Clip, ProjectReply } from '@/lib/types';
import { cn } from '@/lib/utils';
import { callWorking } from '@/lib/workingCall';

interface GpxReply extends ProjectReply {
  summary: { name: string | null; points: number; km: number; hasTimes: boolean; placed: number; timed: number };
}

/** Loads a GPX track: the map follows the real route and the photos without GPS are placed on it by the time they were taken. */
export function GpxSection({ session }: { session: Session }): React.JSX.Element {
  const { t, f } = useT();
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
      const reply = await callWorking(t('music.map.gpx.reading'), () => rpc<GpxReply>('gpx.import', { project: base, path }));
      adopt(reply.project, base);
      const s = reply.summary;
      const loaded = t('music.map.gpx.loaded', { km: f.number(s.km, 1) });
      toast.success(s.placed > 0 ? `${loaded} ${t('music.map.gpx.placed', { count: s.placed })}` : loaded, { description: s.hasTimes ? undefined : t('music.map.gpx.noTimes') });
    } catch (e) {
      toastError(t('music.map.gpx.readFailed'), e);
    } finally {
      setBusy(false);
    }
  };

  const clear = async (): Promise<void> => {
    setBusy(true);
    try {
      const base = current();
      const reply = await callWorking(t('common.applyingChange'), () => rpc<ProjectReply>('gpx.clear', { project: base }));
      adopt(reply.project, base);
    } catch (e) {
      toastError(t('music.map.gpx.clearFailed'), e);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Section title={t('music.map.gpx.title')} hint={t('music.map.gpx.hint')}>
      {track && track.length > 1 ? (
        <div className="flex items-center gap-2 rounded-lg bg-raised/60 py-1.5 pl-3 pr-1.5">
          <Route className="size-4 shrink-0 text-accent-text" />
          <span className="min-w-0 flex-1 truncate text-sm">{t('music.map.gpx.loadedRow')}</span>
          <Button variant="ghost" disabled={busy} onClick={() => void load()}>
            {t('music.map.gpx.change')}
          </Button>
          <Button variant="ghost" size="icon" className="size-8" disabled={busy} onClick={() => void clear()} aria-label={t('music.map.gpx.clearAria')}>
            <Trash2 />
          </Button>
        </div>
      ) : (
        <Button variant="secondary" className="w-full" disabled={busy} onClick={() => void load()}>
          <Route /> {busy ? t('music.map.gpx.reading') : t('music.map.gpx.load')}
        </Button>
      )}
    </Section>
  );
}

const CORNERS: { id: 'tl' | 'tr' | 'bl' | 'br'; at: string }[] = [
  { id: 'tl', at: 'left-1.5 top-1.5' },
  { id: 'tr', at: 'right-1.5 top-1.5' },
  { id: 'bl', at: 'bottom-1.5 left-1.5' },
  { id: 'br', at: 'bottom-1.5 right-1.5' },
];

/** The small map in a corner of a photo or video that shows where on the track it was taken. Only offered when a GPX is loaded. */
export function MiniMapSection({ session, clipId }: { session: Session; clipId: string }): React.JSX.Element | null {
  const { t } = useT();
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
    <Section title={t('music.map.mini.title')} hint={t('music.map.mini.hint')}>
      <label className="flex items-center justify-between gap-4">
        <span className="text-sm">{t('music.map.mini.putHere')}</span>
        <Switch checked={corner !== null} onCheckedChange={(on) => set([clipId], on ? 'br' : null)} aria-label={t('music.map.mini.title')} />
      </label>
      {corner ? (
        <>
          <div className="relative aspect-video w-full rounded-lg border border-border bg-raised" role="radiogroup" aria-label={t('music.map.mini.cornerAria')}>
            {CORNERS.map((c) => (
              <button
                key={c.id}
                type="button"
                role="radio"
                aria-checked={corner === c.id}
                aria-label={t(`music.map.corner.${c.id}` as const)}
                title={t(`music.map.corner.${c.id}` as const)}
                onClick={() => set([clipId], c.id)}
                className={cn('absolute h-7 w-9 rounded-md border transition-colors', c.at, corner === c.id ? 'border-accent bg-accent' : 'border-border bg-surface hover:border-accent')}
              />
            ))}
          </div>
          <Button variant="ghost" className="w-full" onClick={() => set(all, corner)}>
            {t('music.map.mini.putAll')}
          </Button>
        </>
      ) : null}
    </Section>
  );
}
