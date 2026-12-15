import { useModelFeature } from '@/lib/modelFeatures';
import { Check, Circle, ScanFace, Square, SquareDashed, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import type { OverlayItem } from 'muninn-renderer';
import { choiceClass, Section, Shell } from '@/components/inspector/parts';
import { SliderRow } from '@/components/text/TextPanel';
import { TrackSection } from '@/components/track/TrackSection';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Spinner } from '@/components/ui/spinner';
import { visibleSeconds } from '@/lib/edit';
import { addOverlay, overlayLabel, patchOverlay, removeOverlay } from '@/lib/overlay';
import { friendlyError } from '@/lib/errors';
import { f, t, useT } from '@/lib/i18n';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import { cn } from '@/lib/utils';
import { callWorking } from '@/lib/workingCall';
import { ModelOffer } from '@/components/ModelOffer';

const pct = (v: number): string => f.percent(v);
const secs = (v: number): string => t('common.seconds_short', { value: f.number(v, 1) });

function shapes(): { value: string; label: string; icon: React.ReactNode }[] {
  return [
  { value: 'circle', label: t('overlay.blur.shapeCircle'), icon: <Circle /> },
  { value: 'rounded', label: t('overlay.blur.shapeRounded'), icon: <SquareDashed /> },
  { value: 'none', label: t('overlay.blur.shapeSquare'), icon: <Square /> },
  ];
}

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
  useT();
  const facesReady = useModelFeature('faces') !== false;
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
      toast(t('overlay.blur.videoOnly'), { description: t('overlay.blur.videoOnlyHint') });
      return;
    }
    setBusy(true);
    try {
      const reply = await callWorking(t('overlay.blur.searching'), (onProgress) => rpc<{ items: OverlayItem[]; faces: number }>('blur.faces', { project: session.project, clipId: video.id, style: mosaic ? 'mosaic' : 'soft', strength: item.strength ?? 0.7 }, onProgress), { cancel: true });
      if (reply.items.length === 0) {
        toast(t('overlay.blur.noFaces'), { description: t('overlay.blur.noFacesHint') });
        return;
      }
      session.edit((p) => reply.items.reduce((acc, it) => addOverlay(acc, it), removeOverlay(p, item.id)), { kind: 'none' });
      onSelect(reply.items[0]!.id);
      toast.success(t('overlay.blur.blurred', { count: reply.items.length }), { description: t('overlay.blur.blurredHint') });
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('overlay.blur.searchFailed'), { description: friendlyError(e) });
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <Shell title={overlayLabel(item)} subtitle={video ? t('overlay.blur.onVideo') : t('overlay.blur.onScene')} scrollKey={item.id} onClose={onClose}>
      <p className="text-xs text-muted-foreground">{t('overlay.blur.dragHint')}</p>

      <Section title={t('overlay.blur.howTitle')}>
        <Segmented
          label={t('overlay.blur.howTitle')}
          className="w-full [&>button]:flex-1"
          value={mosaic ? 'mosaic' : 'soft'}
          onChange={(v) => edit({ source: v === 'mosaic' ? 'blur:mosaic' : 'blur:soft' })}
          options={[
            { value: 'soft', label: t('overlay.blur.soft') },
            { value: 'mosaic', label: t('overlay.blur.mosaic') },
          ]}
        />
        <SliderRow label={t('overlay.blur.strength')} value={item.strength ?? 0.6} min={0.1} max={1} step={0.05} format={pct} onLive={(v) => live({ strength: v })} onCommit={(v) => edit({ strength: v })} />
      </Section>

      <Section title={t('overlay.blur.sizeShape')}>
        <SliderRow label={t('common.size')} value={item.width} min={0.03} max={1} step={0.01} format={pct} onLive={(v) => live({ width: v })} onCommit={(v) => edit({ width: v })} />
        <div role="group" aria-label={t('overlay.blur.shape')} className="grid grid-cols-3 gap-1.5">
          {shapes().map((s) => (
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
        <SliderRow label={t('overlay.blur.feather')} value={item.mask.feather} min={0} max={1} step={0.05} format={pct} onLive={(v) => live({ mask: { ...item.mask, feather: v } })} onCommit={(v) => edit({ mask: { ...item.mask, feather: v } })} />
      </Section>

      <Section title={t('overlay.when.title')}>
        {item.anchor === 'clip' && sceneLength !== null ? (
          <Segmented
            label={t('overlay.when.title')}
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
              { value: 'scene', label: t('overlay.blur.wholeScene') },
              { value: 'part', label: t('overlay.blur.somePart') },
            ]}
          />
        ) : null}
        {showTiming ? (
          <>
            {item.anchor === 'clip' ? <SliderRow label={t('overlay.when.startsAfter')} value={item.start} min={0} max={20} step={0.1} format={secs} onCommit={(v) => edit({ start: v })} /> : null}
            <SliderRow label={t('overlay.when.length')} value={item.duration} min={0.5} max={Math.max(30, Math.ceil(item.duration))} step={0.5} format={secs} onLive={(v) => live({ duration: v })} onCommit={(v) => edit({ duration: v })} />
            <Button variant="secondary" className="w-full" onClick={() => edit({ anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10) })}>
              {t('overlay.when.wholeFilm')}
            </Button>
          </>
        ) : null}
      </Section>

      {video ? (
        <Section title={t('overlay.blur.facesTitle')} hint={t('overlay.blur.facesHint')}>
          <Button variant="secondary" className="w-full" disabled={busy || !facesReady} onClick={() => void findFaces()}>
            {busy ? <Spinner /> : <ScanFace />} {t('overlay.blur.blurFaces')}
          </Button>
          {!facesReady ? <ModelOffer pack="faces" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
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
          <Check /> {t('overlay.panel.done')}
        </Button>
        <Button
          variant="danger"
          className="w-full"
          onClick={() => {
            session.edit((p) => removeOverlay(p, item.id), { kind: 'none' });
            onClose();
          }}
        >
          <Trash2 /> {t('common.remove')}
        </Button>
      </div>
    </Shell>
  );
}
