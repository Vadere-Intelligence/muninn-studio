import { AudioLines, Mic, PictureInPicture2, ScanFace, Snowflake, Sticker, Type } from 'lucide-react';
import * as React from 'react';
import { PARTICLE_STYLES, type PlanOverlay, type PlanText } from 'muninn-renderer';
import { PlayheadLine } from '@/components/AtTime';
import { Tip } from '@/components/ui/tooltip';
import { dataLabel } from '@/lib/dataLabels';
import { t, useT } from '@/lib/i18n';
import { fileName, overlayLabel } from '@/lib/overlay';
import type { ClockStore } from '@/lib/playhead';
import type { AudioClip } from '@/lib/types';
import { cn } from '@/lib/utils';

interface Entry {
  key: string;
  start: number;
  end: number;
  name: string;
  tip: string;
  icon: React.ReactNode;
  tone: string;
  selected: boolean;
  onClick: () => void;
}

/** What an overlay is called on screen: its Spanish kind and the name of the file or sticker. */
function overlayName(o: PlanOverlay): string {
  if (o.item.kind === 'particles') {
    const style = PARTICLE_STYLES.find((x) => `particles:${x.id}` === o.item.source);
    return style ? t('editor.combinedLane.particlesNamed', { name: dataLabel('particle', style.id, style.label) }) : t('editor.combinedLane.particles');
  }
  const kind = overlayLabel(o.item);
  if (o.item.kind === 'blur') {
    return kind;
  }
  if (o.item.kind === 'sticker') {
    return `${kind}: ${o.item.source.replace('sticker:', '').replace(/-/g, ' ')}`;
  }
  return `${kind}: ${fileName(o.item.source).replace(/\.[^.]+$/, '')}`;
}

/**
 * One thin lane for everything laid over the film in the storyboard view: texts, pictures, stickers, voice and sounds. It only exists when there is
 * something to show; the full lanes (with moving and stretching) live in the timeline view.
 */
export function CombinedLane({
  texts,
  overlays,
  voice,
  effects,
  fps,
  duration,
  clock,
  selectedText,
  selectedOverlay,
  selectedAudio,
  onText,
  onOverlay,
  onAudio,
}: {
  texts: PlanText[];
  overlays: PlanOverlay[];
  voice: AudioClip[];
  effects: AudioClip[];
  fps: number;
  duration: number;
  clock: ClockStore;
  selectedText: string | null;
  selectedOverlay: string | null;
  selectedAudio: string | null;
  onText: (id: string) => void;
  onOverlay: (id: string) => void;
  onAudio: (kind: 'voice' | 'sounds', id: string) => void;
}): React.JSX.Element | null {
  const { t } = useT();
  const entries: Entry[] = [
    ...texts.map<Entry>((tx) => {
      const label = tx.item.text.replace(/^# /, '').split('\n')[0] ?? '';
      return {
        key: `t-${tx.id}`,
        start: tx.startFrame / fps,
        end: (tx.startFrame + tx.frames) / fps,
        name: label,
        tip: t('editor.combinedLane.textTip', { label }),
        icon: <Type />,
        tone: tx.item.auto ? 'bg-muted-foreground/35 hover:bg-muted-foreground/55' : 'bg-accent/45 hover:bg-accent/70',
        selected: selectedText === tx.id,
        onClick: () => onText(tx.id),
      };
    }),
    ...overlays.map<Entry>((o) => ({
      key: `o-${o.id}`,
      start: o.startFrame / fps,
      end: (o.startFrame + o.frames) / fps,
      name: overlayName(o),
      tip: overlayName(o),
      icon: o.item.kind === 'sticker' ? <Sticker /> : o.item.kind === 'blur' ? <ScanFace /> : o.item.kind === 'particles' ? <Snowflake /> : <PictureInPicture2 />,
      tone: o.item.kind === 'sticker' ? 'bg-sky-500/45 hover:bg-sky-500/70' : 'bg-emerald-500/45 hover:bg-emerald-500/70',
      selected: selectedOverlay === o.id,
      onClick: () => onOverlay(o.id),
    })),
    ...voice.map<Entry>((c) => ({
      key: `v-${c.id}`,
      start: c.start,
      end: c.start + c.duration,
      name: c.label?.trim() || t('editor.combinedLane.voice'),
      tip: t('editor.combinedLane.voiceTip', { label: c.label?.trim() || t('editor.combinedLane.unnamed') }),
      icon: <Mic />,
      tone: 'bg-violet-500/45 hover:bg-violet-500/70',
      selected: selectedAudio === c.id,
      onClick: () => onAudio('voice', c.id),
    })),
    ...effects.map<Entry>((c) => ({
      key: `e-${c.id}`,
      start: c.start,
      end: c.start + c.duration,
      name: c.label?.trim() || t('editor.combinedLane.sound'),
      tip: t('editor.combinedLane.soundTip', { label: c.label?.trim() || t('editor.combinedLane.unnamed') }),
      icon: <AudioLines />,
      tone: 'bg-[#f2b63d]/45 hover:bg-[#f2b63d]/70',
      selected: selectedAudio === c.id,
      onClick: () => onAudio('sounds', c.id),
    })),
  ].sort((a, b) => a.start - b.start);
  if (entries.length === 0) {
    return null;
  }

  // Pieces that overlap in time go on a second row (at most two: this is a glance).
  const rows: Entry[][] = [[], []];
  for (const e of entries) {
    const row = rows.find((r) => (r[r.length - 1] ? (r[r.length - 1] as Entry).end <= e.start : true)) ?? rows[1]!;
    row.push(e);
  }
  const rowCount = rows[1]!.length > 0 ? 2 : 1;
  const total = Math.max(1, duration);

  return (
    <div className="relative rounded-md bg-raised/60" style={{ height: rowCount * 20 + 4 }} aria-label={t('editor.combinedLane.label')} data-testid="combined-lane">
      {rows.map((row, ri) =>
        row.map((e) => {
          const left = (e.start / total) * 100;
          const width = Math.max(0.8, ((e.end - e.start) / total) * 100);
          return (
            <Tip key={e.key} label={e.tip}>
              <button
                type="button"
                onClick={e.onClick}
                aria-pressed={e.selected}
                aria-label={e.tip}
                className={cn(
                  'absolute flex h-4 min-w-7 items-center gap-1 overflow-hidden rounded-sm px-1 text-left text-[10px] leading-4 text-foreground transition-colors [&_svg]:size-3 [&_svg]:shrink-0',
                  e.selected ? 'bg-accent text-accent-foreground' : e.tone,
                )}
                style={{ left: `${left}%`, width: `${Math.min(width, 100 - left)}%`, top: 2 + ri * 20 }}
              >
                {e.icon}
                <span className="truncate">{e.name}</span>
              </button>
            </Tip>
          );
        }),
      )}
      <PlayheadLine clock={clock} duration={duration} className="pointer-events-none absolute inset-y-0 w-px bg-foreground/60" />
    </div>
  );
}
