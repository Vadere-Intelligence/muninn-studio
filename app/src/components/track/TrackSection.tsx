import { Crosshair, LocateFixed, Target, Unlink } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Section } from '@/components/inspector/parts';
import { SliderRow } from '@/components/text/TextPanel';
import { TrackDialog } from '@/components/track/TrackDialog';
import { Button } from '@/components/ui/button';
import { visibleSeconds } from '@/lib/edit';
import type { Session } from '@/lib/session';
import { describeTrack, trackIsValid, withManualKeyframe, type TrackSpec } from '@/lib/track';
import { useT } from '@/lib/i18n';
import type { Clip } from '@/lib/types';

/** What the section needs to know about the item it pins (a text or an overlay). */
export interface TrackedItem {
  anchor: 'clip' | 'time' | 'end';
  clipId?: string | null;
  start: number;
  duration: number;
  track?: TrackSpec | null;
}

export interface TrackSectionProps {
  session: Session;
  item: TrackedItem;
  /** Is it text? A pinned text goes above the object, a sticker or a picture sits on it. */
  isText: boolean;
  clipStarts: Map<string, number>;
  /** Playhead, in film seconds. */
  time: number;
  /** Writes the changes to the item (saved, undoable). */
  onPatch: (change: { track?: TrackSpec | null; anchor?: 'clip' | 'time'; clipId?: string | null; start?: number; duration?: number }) => void;
}

/** "Pegar a un objeto": follow something that moves in a video so the text, the sticker or the picture stays on it. */
export function TrackSection({ session, item, isText, clipStarts, time, onPatch }: TrackSectionProps): React.JSX.Element {
  const { t } = useT();
  const film = session.project.films[0]!;
  const clips = film.tracks.visual;
  const videos = clips.filter((c) => c.kind === 'video');
  const [dialog, setDialog] = useState<'draw' | 'fix' | null>(null);
  const valid = trackIsValid(item.track, clips);
  const track = valid ? item.track! : null;

  // The scene to start with: the one under the playhead if it is a video, else the one the item hangs on, else the first video.
  const under = [...clips].reverse().find((c) => (clipStarts.get(c.id) ?? Infinity) <= time + 0.001);
  const preferred = under?.kind === 'video' ? under : videos.find((c) => c.id === item.clipId) ?? videos[0];
  const trackedClip = track ? clips.find((c) => c.id === track.clipId) : undefined;

  if (videos.length === 0) {
    return (
      <Section title={t('tools.track.title')} hint={t('tools.track.needVideoHint')}>
        <Button variant="secondary" className="w-full" disabled>
          <Crosshair /> {t('tools.track.attachMoving')}
        </Button>
      </Section>
    );
  }

  const applyTracked = (next: TrackSpec, clip: Clip): void => {
    const index = clips.indexOf(clip);
    const visible = Math.max(0.5, Math.round(visibleSeconds(film, index) * 10) / 10);
    // A text goes just above the object; a sticker or a picture covers it.
    const offsetY = isText ? -Math.min(0.2, next.boxH / 2 + 0.06) : 0;
    const placed: TrackSpec = { ...next, offsetX: 0, offsetY };
    const sameScene = item.anchor === 'clip' && item.clipId === clip.id;
    onPatch(sameScene ? { track: placed } : { track: placed, anchor: 'clip', clipId: clip.id, start: 0, duration: visible });
  };

  return (
    <Section title={t('tools.track.title')} hint={track ? t('tools.track.hintTracked') : t('tools.track.hintNew')}>
      {track ? (
        <>
          <div className="flex items-start gap-3 rounded-lg bg-raised p-3 text-sm">
            <LocateFixed className="mt-0.5 size-4 shrink-0 text-accent-text" />
            <p className="min-w-0">{describeTrack(track)}.</p>
          </div>
          <SliderRow label={t('tools.track.smoothing')} value={track.smoothing} min={0} max={1} step={0.05} format={(v) => `${Math.round(v * 100)} %`} onCommit={(v) => onPatch({ track: { ...track, smoothing: v } })} />
          <div className="grid grid-cols-2 gap-2">
            <Button variant="secondary" onClick={() => setDialog('fix')} disabled={!trackedClip || (clipStarts.get(trackedClip.id) ?? 0) > time + 0.001}>
              <Target /> {t('tools.track.fixHere')}
            </Button>
            <Button variant="secondary" onClick={() => setDialog('draw')}>
              <Crosshair /> {t('tools.track.trackAgain')}
            </Button>
          </div>
          <Button variant="secondary" className="w-full" onClick={() => onPatch({ track: null })}>
            <Unlink /> {t('tools.track.detach')}
          </Button>
        </>
      ) : (
        <Button variant="secondary" className="w-full" onClick={() => setDialog('draw')}>
          <Crosshair /> {t('tools.track.attachMoving')}
        </Button>
      )}
      <TrackDialog
        open={dialog !== null}
        onOpenChange={(o) => !o && setDialog(null)}
        project={session.project}
        film={film}
        mode={dialog ?? 'draw'}
        clipId={(dialog === 'fix' && trackedClip ? trackedClip : preferred)?.id ?? ''}
        clipStarts={clipStarts}
        time={time}
        track={track}
        onTracked={applyTracked}
        onFixed={(offset, x, y) => track && onPatch({ track: withManualKeyframe(track, offset, x, y) })}
      />
    </Section>
  );
}
