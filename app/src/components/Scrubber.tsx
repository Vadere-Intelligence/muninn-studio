import * as React from 'react';
import { useRef, useState } from 'react';
import { clock } from '@/lib/format';
import { useT } from '@/lib/i18n';

interface Props {
  duration: number;
  time: number;
  chapters: { title: string; time: number }[];
  clipStarts: number[];
  onSeek: (t: number) => void;
}

/** Timeline bar: click or drag to seek; accent marks are chapters, thin lines are cuts between clips. */
export function Scrubber({ duration, time, chapters, clipStarts, onSeek }: Props): React.JSX.Element {
  const { t } = useT();
  const ref = useRef<HTMLDivElement>(null);
  const [hover, setHover] = useState<number | null>(null);
  const dragging = useRef(false);

  const at = (clientX: number): number => {
    const r = ref.current?.getBoundingClientRect();
    if (!r || r.width === 0) {
      return 0;
    }
    return Math.min(1, Math.max(0, (clientX - r.left) / r.width)) * duration;
  };
  const chapterAt = (t: number): string | null => {
    let found: string | null = null;
    for (const c of chapters) {
      if (c.time <= t) {
        found = c.title;
      }
    }
    return found;
  };
  const pct = (t: number): string => `${(Math.min(duration, t) / duration) * 100}%`;

  return (
    <div
      ref={ref}
      role="slider"
      tabIndex={0}
      aria-label={t('editor.scrubber.position')}
      aria-valuemin={0}
      aria-valuemax={Math.round(duration)}
      aria-valuenow={Math.round(time)}
      aria-valuetext={t('editor.scrubber.valueText', { time: clock(time), total: clock(duration) })}
      className="relative h-10 w-full cursor-pointer touch-none"
      onPointerDown={(e) => {
        dragging.current = true;
        e.currentTarget.setPointerCapture(e.pointerId);
        onSeek(at(e.clientX));
      }}
      onPointerMove={(e) => {
        setHover(at(e.clientX));
        if (dragging.current) {
          onSeek(at(e.clientX));
        }
      }}
      onPointerUp={() => {
        dragging.current = false;
      }}
      onPointerLeave={() => setHover(null)}
      onKeyDown={(e) => {
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
          e.preventDefault();
          e.stopPropagation();
          onSeek(time + (e.key === 'ArrowRight' ? 5 : -5));
        }
      }}
    >
      <div className="absolute inset-x-0 top-1/2 h-1.5 -translate-y-1/2 overflow-hidden rounded-full bg-border">
        <div className="h-full bg-accent" style={{ width: pct(time) }} />
      </div>
      {clipStarts.map((s, i) => (
        <span key={i} aria-hidden="true" className="absolute top-1/2 h-1.5 w-px -translate-y-1/2 bg-background/70" style={{ left: pct(s) }} />
      ))}
      {chapters.map((c) => (
        <span key={c.time + c.title} title={t('editor.scrubber.chapter', { title: c.title })} className="absolute top-[3px] flex h-[18px] w-3 -translate-x-1/2 justify-center" style={{ left: pct(c.time) }}>
          <span aria-hidden="true" className="mt-1 h-2.5 w-0.5 rounded-full bg-accent-text" />
        </span>
      ))}
      <span aria-hidden="true" className="absolute top-1/2 size-3.5 -translate-x-1/2 -translate-y-1/2 rounded-full border-2 border-accent bg-background shadow" style={{ left: pct(time) }} />
      {hover !== null ? (
        <div className="pointer-events-none absolute -top-9 -translate-x-1/2 whitespace-nowrap rounded-lg border border-border bg-raised px-2.5 py-1 text-xs shadow-lg" style={{ left: pct(hover) }}>
          <span className="tabular">{clock(hover)}</span>
          {chapterAt(hover) ? <span className="ml-2 text-muted-foreground">{t('editor.scrubber.chapter', { title: chapterAt(hover) ?? '' })}</span> : null}
        </div>
      ) : null}
    </div>
  );
}
