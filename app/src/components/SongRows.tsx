import { GripVertical, Pause, Play, Repeat, TriangleAlert, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Tip } from '@/components/ui/tooltip';
import { friendlyError } from '@/lib/errors';
import { baseName, clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { useSlow } from '@/lib/slow';
import { songPreviewPath, useSongPreview } from '@/lib/songPreview';
import { cn } from '@/lib/utils';

export interface SongRow {
  /** Stays with the song when the list is reordered. */
  key: string;
  file: string;
  title: string;
  /** The artist or the author. */
  subtitle?: string;
  seconds?: number | null;
  /** Why the song cannot be used. */
  problem?: string | null;
  /** Muninn plays it again to fill the film: it can be heard, but it is not one of the songs, so it is not moved or taken out. They come after the songs. */
  repeat?: boolean;
}

interface Props {
  rows: SongRow[];
  label: string;
  /** Moves the song at `from` to `to` (its place in the result). */
  onMove: (from: number, to: number) => void;
  onRemove: (index: number) => void;
  /** Runs just before a song is heard. */
  onBeforePlay?: () => void;
  className?: string;
}

/** The songs of a film in the order they play: listen to each one, drag it (or use the arrow keys on its handle) to another place, or take it out. */
export function SongRows({ rows, label, onMove, onRemove, onBeforePlay, className }: Props): React.JSX.Element {
  const { t } = useT();
  const [dragFrom, setDragFrom] = useState<number | null>(null);
  const [dragOver, setDragOver] = useState<number | null>(null);
  /** The song that could not be heard, and why: said in its row, so the list keeps its room. */
  const [problem, setProblem] = useState<{ key: string; text: string } | null>(null);
  const tried = useRef('');
  const preview = useSongPreview({ onStart: onBeforePlay, onError: (e) => setProblem({ key: tried.current, text: t('music.panel.playFailed', { detail: friendlyError(e) }) }) });
  const slow = useSlow(preview.starting !== null);
  const list = useRef<HTMLUListElement>(null);
  const moved = useRef<string | null>(null);
  /** Where a song has gone with the keys, for who cannot see it. */
  const [place, setPlace] = useState('');

  const count = rows.filter((r) => !r.repeat).length;
  const lastSong = rows.findLastIndex((r) => !r.repeat);

  // A song that is taken out stops being heard.
  const heard = preview.playing ?? preview.starting;
  const gone = heard !== null && !rows.some((r) => r.key === heard);
  const { stop } = preview;
  useEffect(() => {
    if (gone) {
      stop();
    }
  }, [gone, stop]);

  // The handle keeps the focus when its row moves with the keys, so it can be pressed again.
  useLayoutEffect(() => {
    if (moved.current === null) {
      return;
    }
    const at = rows.findIndex((r) => r.key === moved.current);
    moved.current = null;
    list.current?.children[at]?.querySelector<HTMLElement>('[data-handle]')?.focus();
    if (at >= 0) {
      setPlace(t('music.panel.movedTo', { title: rows[at]!.title, place: at + 1, count }));
    }
  }, [rows, count, t]);

  useEffect(() => {
    if (problem) {
      list.current?.querySelector('[role=alert]')?.scrollIntoView({ block: 'nearest' });
    }
  }, [problem]);

  const endDrag = (): void => {
    setDragFrom(null);
    setDragOver(null);
  };

  return (
    <>
      {/* the list takes the drop, not each row: between two rows the song lands where the line says */}
      <ul
        ref={list}
        className={cn('flex flex-col gap-1.5 overflow-y-auto', className)}
        aria-label={label}
        onDragOver={(e) => {
          if (dragFrom !== null) {
            e.preventDefault();
          }
        }}
        onDrop={(e) => {
          if (dragFrom !== null) {
            e.preventDefault();
            if (dragOver !== null && dragFrom !== dragOver) {
              onMove(dragFrom, dragOver);
            }
          }
          endDrag();
        }}
      >
        {rows.map((row, i) => {
          const on = preview.playing === row.key;
          const target = dragFrom !== null && dragOver === i && dragFrom !== i;
          return (
            <li
              key={row.key}
              draggable={!row.repeat}
              onDragStart={(e) => {
                e.dataTransfer.setData('application/x-muninn-song', String(i));
                e.dataTransfer.effectAllowed = 'move';
                setDragFrom(i);
              }}
              onDragOver={() => {
                if (dragFrom !== null) {
                  setDragOver(row.repeat ? lastSong : i);
                }
              }}
              onDragEnd={endDrag}
              className={cn(
                'group flex min-h-12 shrink-0 items-center gap-1 rounded-lg bg-raised px-1 transition-[box-shadow,opacity]',
                // the line is where the song will land: after this one when it comes from above, before it when it comes from below
                target && (dragFrom < i ? 'shadow-[0_2px_0_0_var(--accent)]' : 'shadow-[0_-2px_0_0_var(--accent)]'),
                dragFrom === i && 'opacity-40',
              )}
            >
              {row.repeat ? (
                <span className="grid h-8 w-5 shrink-0 place-items-center text-muted-foreground">
                  <Repeat className="size-3.5" aria-hidden="true" />
                </span>
              ) : (
                <button
                  type="button"
                  data-handle
                  aria-label={t('music.panel.moveTitle', { title: row.title })}
                  title={t('music.panel.moveHint')}
                  onKeyDown={(e) => {
                    const to = e.key === 'ArrowUp' ? i - 1 : e.key === 'ArrowDown' ? i + 1 : null;
                    if (to === null) {
                      return;
                    }
                    e.preventDefault();
                    if (rows[to] && !rows[to].repeat) {
                      moved.current = row.key;
                      onMove(i, to);
                    }
                  }}
                  className="grid h-8 w-5 shrink-0 cursor-grab place-items-center rounded text-muted-foreground hover:text-foreground focus-visible:outline-2 focus-visible:outline-accent"
                >
                  <GripVertical className="size-4" aria-hidden="true" />
                </button>
              )}
              <Tip label={t(on ? 'music.panel.stop' : 'music.panel.listen')}>
                <Button
                  variant="ghost"
                  size="icon"
                  className={cn('size-8 shrink-0', on && 'text-accent-text')}
                  disabled={!!row.problem}
                  aria-label={t(on ? 'music.panel.stopTitle' : 'music.panel.listenTitle', { title: row.title })}
                  onClick={() => {
                    setProblem(null);
                    tried.current = row.key;
                    void preview.toggle(row.key, () => songPreviewPath(row.file));
                  }}
                >
                  {preview.starting === row.key && slow ? <Spinner /> : on ? <Pause /> : <Play />}
                </Button>
              </Tip>
              <span className={cn('min-w-0 flex-1', problem?.key === row.key && 'py-1.5')} title={row.repeat ? t('music.panel.repeatHint') : baseName(row.file)}>
                <span className="block truncate text-sm font-medium">{row.title}</span>
                {row.problem ? (
                  <span className="flex items-center gap-1 truncate text-xs text-destructive" title={row.problem}>
                    <TriangleAlert className="size-3.5 shrink-0" aria-hidden="true" /> <span className="truncate">{row.problem}</span>
                  </span>
                ) : problem?.key === row.key ? (
                  <span role="alert" className="block break-words text-xs text-destructive">
                    {problem.text}
                  </span>
                ) : row.seconds ? (
                  <span className="flex text-xs text-muted-foreground">
                    {row.subtitle ? <span className="min-w-0 truncate">{row.subtitle}</span> : null}
                    <span className="shrink-0 whitespace-pre">{`${row.subtitle ? ' · ' : ''}${clock(row.seconds)}`}</span>
                  </span>
                ) : null}
              </span>
              {row.repeat ? null : (
                <Tip label={t('music.panel.remove')}>
                  <Button variant="ghost" size="icon" className="size-8 shrink-0" onClick={() => onRemove(i)} aria-label={t('music.panel.removeTitle', { title: row.title })}>
                    <X />
                  </Button>
                </Tip>
              )}
            </li>
          );
        })}
      </ul>
      <p role="status" className="sr-only">
        {place}
      </p>
    </>
  );
}
