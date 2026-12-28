import { Music2, Pencil, Plus, X } from 'lucide-react';
import { Reorder } from 'motion/react';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { PlayheadLine } from '@/components/AtTime';
import { AfterAWhile } from '@/components/ui/loading';
import { Skeleton } from '@/components/ui/skeleton';
import { Tip } from '@/components/ui/tooltip';
import { withoutRepeats } from '@/lib/edit';
import { baseName, clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { shownTitle, useOriginalTitles } from '@/lib/libraryTitles';
import type { ClockStore } from '@/lib/playhead';
import { rpc } from '@/lib/rpc';
import type { Film, Song } from '@/lib/types';
import { cn } from '@/lib/utils';

export interface Wave {
  peaks: number[];
  duration: number;
}

const waves = new Map<string, Promise<Wave>>();

export function waveform(file: string): Promise<Wave> {
  let p = waves.get(file);
  if (!p) {
    p = rpc<Wave>('media.waveform', { file, buckets: 400 }).promise;
    waves.set(file, p);
    p.catch(() => waves.delete(file));
  }
  return p;
}

function Block({ song, label, onRemove, canRemove, width }: { song: Song; label: string; onRemove: () => void; canRemove: boolean; width: number }): React.JSX.Element {
  const { t } = useT();
  const canvas = useRef<HTMLCanvasElement>(null);
  const [wave, setWave] = useState<Wave | null>(null);
  const [reading, setReading] = useState(true);

  useEffect(() => {
    let alive = true;
    void waveform(song.file)
      .then((w) => alive && setWave(w))
      .catch(() => undefined)
      .finally(() => alive && setReading(false));
    return () => {
      alive = false;
    };
  }, [song.file]);

  useEffect(() => {
    const c = canvas.current;
    const ctx = c?.getContext('2d');
    if (!c || !ctx) {
      return;
    }
    const w = (c.width = Math.max(40, Math.round(width * 2)));
    const h = (c.height = 80);
    ctx.clearRect(0, 0, w, h);
    const accent = getComputedStyle(document.documentElement).getPropertyValue('--accent').trim() || '#35c4ce';
    if (wave && wave.peaks.length > 0 && wave.duration > 0) {
      const from = Math.floor(((song.in ?? 0) / wave.duration) * wave.peaks.length);
      const to = Math.max(from + 1, Math.ceil((((song.in ?? 0) + song.duration) / wave.duration) * wave.peaks.length));
      ctx.fillStyle = accent;
      ctx.globalAlpha = 0.55;
      const bars = Math.floor(w / 3);
      for (let i = 0; i < bars; i++) {
        const idx = from + Math.floor((i / bars) * (to - from));
        const peak = Math.min(1, wave.peaks[Math.min(wave.peaks.length - 1, idx)] ?? 0);
        const bh = Math.max(2, peak * (h - 10));
        ctx.fillRect(i * 3, (h - bh) / 2, 2, bh);
      }
    }
    // Faint bar lines from the song's tempo.
    if (song.bpm && song.bpm > 0) {
      const bar = (60 / song.bpm) * 4;
      ctx.globalAlpha = 0.18;
      ctx.fillStyle = getComputedStyle(document.documentElement).getPropertyValue('--foreground').trim() || '#fff';
      for (let t = bar; t < song.duration; t += bar) {
        ctx.fillRect(Math.round((t / song.duration) * w), 0, 1, 14);
      }
    }
  }, [wave, song, width]);

  return (
    <div className="group relative h-full overflow-hidden rounded-md border border-border bg-raised">
      <canvas ref={canvas} className="absolute inset-0 size-full" aria-hidden="true" />
      {reading ? (
        <AfterAWhile className="absolute inset-x-1 inset-y-[30%]">
          <Skeleton className="size-full" />
        </AfterAWhile>
      ) : null}
      <span className="absolute inset-x-1.5 bottom-0.5 truncate text-[11px] leading-4 text-foreground/90">{label}</span>
      {canRemove ? (
        <button
          type="button"
          onClick={onRemove}
          onPointerDown={(e) => e.stopPropagation()}
          aria-label={t('timeline.musicLane.remove', { name: label })}
          className="absolute right-0.5 top-0.5 grid size-5 place-items-center rounded bg-background/80 text-muted-foreground opacity-0 transition-opacity hover:text-destructive focus-visible:opacity-100 group-hover:opacity-100"
        >
          <X className="size-3" />
        </button>
      ) : null}
    </div>
  );
}

/** The soundtrack under the scrub bar: one block per song (drag to reorder), its wave and the bars of its tempo. */
export const MusicLane = React.memo(function MusicLane({ film, duration, clock: playhead, onChange, onRemove, onAdd, compact = false }: { film: Film; duration: number; clock: ClockStore; onChange: (songs: Song[]) => void; onRemove: (index: number) => void; onAdd: () => void; compact?: boolean }): React.JSX.Element {
  const { t } = useT();
  const music = film.tracks.audio.find((t) => t.kind === 'music');
  const songs = useMemo(() => music?.songs ?? [], [music]);
  const crossfade = music?.crossfade ?? 0;
  const keys = useMemo(() => songs.map((s, i) => `${i}|${s.file}`), [songs]);
  const count = withoutRepeats(songs).length;
  const isRepeat = (key: string): boolean => songs[keys.indexOf(key)]?.repeat === true;
  const [order, setOrder] = useState(keys);
  const orderRef = useRef(order);
  const box = useRef<HTMLDivElement>(null);
  const [boxWidth, setBoxWidth] = useState(600);

  useEffect(() => {
    orderRef.current = keys;
    setOrder(keys);
  }, [keys]);
  useEffect(() => {
    const el = box.current;
    if (!el) {
      return;
    }
    const ro = new ResizeObserver(() => setBoxWidth(el.clientWidth));
    ro.observe(el);
    setBoxWidth(el.clientWidth);
    return () => ro.disconnect();
  }, []);

  const spanOf = (i: number): number => Math.max(1, songs[i]!.duration - (i < songs.length - 1 ? crossfade : 0));
  // each block is where its song sounds, as the playhead goes: what plays after the film has ended stays out of the strip
  const total = Math.max(1, duration);
  const titles = useOriginalTitles();
  const label = (s: Song): string => shownTitle(titles, s.libraryId, s.title && s.title.trim() ? s.title : baseName(s.file).replace(/\.[^.]+$/, ''));

  return (
    <div className={cn('relative flex items-stretch gap-1.5', compact ? 'h-6' : 'h-11')} ref={box}>
      <Reorder.Group
        as="div"
        axis="x"
        values={order}
        onReorder={(dragged) => {
          // the repeats that fill the film stay after its songs
          const next = [...dragged.filter((k) => !isRepeat(k)), ...dragged.filter(isRepeat)];
          orderRef.current = next;
          setOrder(next);
        }}
        className="relative flex min-w-0 flex-1 overflow-x-clip"
        aria-label={t('editor.musicLane.songs')}
      >
        {order.map((key) => {
          const i = keys.indexOf(key);
          const song = songs[i];
          if (!song) {
            return null;
          }
          const name = song.repeat ? t('timeline.songRepeat', { title: label(song) }) : label(song);
          return (
            <Reorder.Item
              key={key}
              as="div"
              value={key}
              drag={song.repeat ? false : 'x'}
              className={cn('relative min-w-0 shrink-0 pr-[3px]', song.repeat ? 'opacity-60' : 'cursor-grab active:cursor-grabbing')}
              style={{ width: `${(100 * spanOf(i)) / total}%` }}
              whileDrag={{ scale: 1.03, zIndex: 20 }}
              transition={{ type: 'spring', stiffness: 520, damping: 40 }}
              onDragEnd={() => {
                const next = orderRef.current;
                if (next.join() !== keys.join()) {
                  onChange(next.map((k) => songs[keys.indexOf(k)]!));
                }
              }}
            >
              <Tip label={`${name}${song.artist ? ` · ${song.artist}` : ''} · ${clock(song.duration)}`}>
                <div className="h-full">
                  <Block song={song} label={name} width={(boxWidth * spanOf(i)) / total} canRemove={!song.repeat && count > 1} onRemove={() => onRemove(i)} />
                </div>
              </Tip>
            </Reorder.Item>
          );
        })}
      </Reorder.Group>
      {songs.length === 0 ? (
        <button type="button" onClick={onAdd} className="flex flex-1 items-center rounded-md border border-dashed border-border px-3 text-xs text-muted-foreground transition-colors hover:border-accent hover:text-accent-text">
          {t('editor.musicLane.emptyAdd')}
        </button>
      ) : null}
      {compact ? null : (
        <Tip label={t('editor.musicLane.add')}>
          <button type="button" onClick={onAdd} aria-label={t('editor.musicLane.add')} className="grid w-9 shrink-0 place-items-center rounded-md border border-dashed border-border text-muted-foreground transition-colors hover:border-accent hover:text-accent-text">
            <Plus className="size-4" />
          </button>
        </Tip>
      )}
      <PlayheadLine clock={playhead} duration={duration} inset={compact ? 0 : 44} className="pointer-events-none absolute inset-y-0 w-px bg-accent" />
    </div>
  );
});

/** «♪ 1 canción» beside the music lane: the obvious way to change the music (it opens the list of songs). */
export function MusicLabel({ count, pressed = false, onOpen }: { count: number; pressed?: boolean; onOpen: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <Tip label={t('editor.musicLane.change')}>
      <button
        type="button"
        onClick={onOpen}
        aria-pressed={pressed}
        className={cn('-ml-2 flex h-6 w-fit items-center gap-1.5 rounded-md px-2 text-xs text-muted-foreground transition-colors hover:bg-raised hover:text-foreground focus-visible:outline-2 focus-visible:outline-accent', pressed && 'text-accent-text')}
      >
        <Music2 className="size-3.5" /> {count === 0 ? t('editor.musicLane.none') : t('common.songs', { count })}
        <Pencil className="size-3 opacity-70" aria-hidden="true" />
      </button>
    </Tip>
  );
}
