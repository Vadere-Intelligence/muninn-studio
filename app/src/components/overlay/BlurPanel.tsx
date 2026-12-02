import { Check, Circle, Loader2, ScanFace, Square, SquareDashed, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import type { OverlayItem } from 'muninn-renderer';
import { choiceClass, Section, Shell } from '@/components/inspector/parts';
import { SliderRow } from '@/components/text/TextPanel';
import { TrackSection } from '@/components/track/TrackSection';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { seconds1, visibleSeconds } from '@/lib/edit';
import { addOverlay, overlayLabel, patchOverlay, removeOverlay } from '@/lib/overlay';
import { friendlyError } from '@/lib/errors';
import { rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import { cn } from '@/lib/utils';

const pct = (v: number): string => `${Math.round(v * 100)} %`;

const SHAPES: { value: string; label: string; icon: React.ReactNode }[] = [
  { value: 'circle', label: 'Redonda', icon: <Circle /> },
  { value: 'rounded', label: 'Redondeada', icon: <SquareDashed /> },
  { value: 'none', label: 'Recta', icon: <Square /> },
];

/** Width of a tracked box as a fraction of the frame, with a margin around the object (the picture may be cropped by the frame). */
function frameWidthOf(boxW: number, clip: { sourceWidth: number; sourceHeight: number; fit: string }, frame: { width: number; height: number }): number {
  const sx = frame.width / Math.max(1, clip.sourceWidth);
  const sy = frame.height / Math.max(1, clip.sourceHeight);
  const scale = clip.fit === 'cover' ? Math.max(sx, sy) : Math.min(sx, sy);
  return Math.min(1, Math.max(0.03, (boxW * 1.4 * clip.sourceWidth * scale) / frame.width));
}

export interface BlurPanelProps {
  session: Session;
  item: OverlayItem;
  clipStarts: Map<string, number>;
  filmSeconds: number;
  time: number;
  onSelect: (id: string | null) => void;
  onClose: () => void;
  onLive: (id: string, change: Partial<OverlayItem>) => void;
}

/** Hide a face or a patch of the picture: blur or mosaic over a shape that can follow an object or every face of a video scene. */
export function BlurPanel({ session, item, clipStarts, filmSeconds, time, onSelect, onClose, onLive }: BlurPanelProps): React.JSX.Element {
  const film = session.project.films[0]!;
  const [busy, setBusy] = useState(false);
  const edit = (change: Partial<OverlayItem>): void => session.edit((p) => patchOverlay(p, item.id, change), { kind: 'none' });
  const live = (change: Partial<OverlayItem>): void => onLive(item.id, change);
  const mosaic = item.source === 'blur:mosaic';
  const scene = film.tracks.visual.find((c) => c.id === item.clipId);
  const video = scene?.kind === 'video' ? scene : undefined;
  const sceneIndex = scene ? film.tracks.visual.indexOf(scene) : -1;
  const sceneLength = sceneIndex >= 0 ? Math.round(visibleSeconds(film, sceneIndex) * 10) / 10 : null;
  const [partOpen, setPartOpen] = useState(false);
  const wholeScene = item.anchor === 'clip' && sceneLength !== null && item.start < 0.05 && Math.abs(item.duration - sceneLength) < 0.15;
  const showTiming = !wholeScene || partOpen;

  const findFaces = async (): Promise<void> => {
    if (!video) {
      toast('Esto solo busca caras en vídeos', { description: 'Pon el difuminado sobre una escena de vídeo.' });
      return;
    }
    setBusy(true);
    const t = toast.loading('Buscando caras…');
    try {
      const reply = await rpc<{ items: OverlayItem[]; faces: number }>('blur.faces', { project: session.project, clipId: video.id, style: mosaic ? 'mosaic' : 'soft', strength: item.strength ?? 0.7 }).promise;
      if (reply.items.length === 0) {
        toast('No he encontrado caras', { id: t, description: 'Prueba a marcar la zona a mano con «Pegar a un objeto».' });
        return;
      }
      session.edit((p) => reply.items.reduce((acc, it) => addOverlay(acc, it), removeOverlay(p, item.id)), { kind: 'none' });
      onSelect(reply.items[0]!.id);
      toast.success(reply.items.length === 1 ? 'Una cara difuminada' : `${reply.items.length} caras difuminadas`, { id: t, description: 'Cada una sigue a su persona. Puedes ajustarlas una a una.' });
    } catch (e) {
      toast.error('No se han podido buscar las caras', { id: t, description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <Shell title={overlayLabel(item)} subtitle={video ? 'Sobre un vídeo' : 'Sobre la escena'} scrollKey={item.id} onClose={onClose}>
      <p className="text-xs text-muted-foreground">Arrástralo en la imagen. La esquina cambia el tamaño.</p>

      <Section title="Cómo se tapa">
        <Segmented
          label="Cómo se tapa"
          className="w-full [&>button]:flex-1"
          value={mosaic ? 'mosaic' : 'soft'}
          onChange={(v) => edit({ source: v === 'mosaic' ? 'blur:mosaic' : 'blur:soft' })}
          options={[
            { value: 'soft', label: 'Desenfoque' },
            { value: 'mosaic', label: 'Mosaico' },
          ]}
        />
        <SliderRow label="Fuerza" value={item.strength ?? 0.6} min={0.1} max={1} step={0.05} format={pct} onLive={(v) => live({ strength: v })} onCommit={(v) => edit({ strength: v })} />
      </Section>

      <Section title="Tamaño y forma">
        <SliderRow label="Tamaño" value={item.width} min={0.03} max={1} step={0.01} format={pct} onLive={(v) => live({ width: v })} onCommit={(v) => edit({ width: v })} />
        <div role="group" aria-label="Forma" className="grid grid-cols-3 gap-1.5">
          {SHAPES.map((s) => (
            <button
              key={s.value}
              type="button"
              aria-pressed={item.mask.shape === s.value}
              onClick={() => edit({ mask: { ...item.mask, shape: s.value }, radius: s.value === 'none' ? 0.1 : item.radius })}
              className={cn('flex h-14 flex-col items-center justify-center gap-1 rounded-lg text-[11px] [&_svg]:size-4', choiceClass(item.mask.shape === s.value))}
            >
              {s.icon}
              {s.label}
            </button>
          ))}
        </div>
        <SliderRow label="Borde suave" value={item.mask.feather} min={0} max={1} step={0.05} format={pct} onLive={(v) => live({ mask: { ...item.mask, feather: v } })} onCommit={(v) => edit({ mask: { ...item.mask, feather: v } })} />
      </Section>

      <Section title="Cuándo se ve">
        {item.anchor === 'clip' && sceneLength !== null ? (
          <Segmented
            label="Cuándo se ve"
            className="w-full [&>button]:flex-1"
            value={showTiming ? 'part' : 'scene'}
            onChange={(v) => {
              if (v === 'scene') {
                setPartOpen(false);
                edit({ start: 0, duration: sceneLength });
              } else {
                setPartOpen(true);
              }
            }}
            options={[
              { value: 'scene', label: 'Toda la escena' },
              { value: 'part', label: 'Solo un rato' },
            ]}
          />
        ) : null}
        {showTiming ? (
          <>
            {item.anchor === 'clip' ? <SliderRow label="Empieza tras" value={item.start} min={0} max={20} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ start: v })} /> : null}
            <SliderRow label="Cuánto dura" value={item.duration} min={0.5} max={Math.max(30, Math.ceil(item.duration))} step={0.5} format={(v) => `${seconds1(v)} s`} onLive={(v) => live({ duration: v })} onCommit={(v) => edit({ duration: v })} />
            <Button variant="secondary" className="w-full" onClick={() => edit({ anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10) })}>
              Que se vea en toda la película
            </Button>
          </>
        ) : null}
      </Section>

      {video ? (
        <Section title="Caras" hint="Busca las caras de esta escena y pone un difuminado en cada una.">
          <Button variant="secondary" className="w-full" disabled={busy} onClick={() => void findFaces()}>
            {busy ? <Loader2 className="animate-spin" /> : <ScanFace />} Difuminar las caras de la escena
          </Button>
        </Section>
      ) : null}

      <TrackSection
        session={session}
        item={item}
        isText={false}
        clipStarts={clipStarts}
        time={time}
        onPatch={(change) => {
          const tracked = change.track && change.track !== item.track && change.track.boxW !== item.track?.boxW ? film.tracks.visual.find((c) => c.id === change.track!.clipId) : undefined;
          const size = tracked && change.track ? { width: frameWidthOf(change.track.boxW, tracked, session.project.output) } : {};
          edit({ ...(change as Partial<OverlayItem>), ...size });
        }}
      />

      <div className="space-y-2 border-t border-border pt-5">
        <Button variant="secondary" className="w-full" onClick={onClose}>
          <Check /> Listo
        </Button>
        <Button
          variant="danger"
          className="w-full"
          onClick={() => {
            session.edit((p) => removeOverlay(p, item.id), { kind: 'none' });
            onClose();
          }}
        >
          <Trash2 /> Quitar
        </Button>
      </div>
    </Shell>
  );
}
