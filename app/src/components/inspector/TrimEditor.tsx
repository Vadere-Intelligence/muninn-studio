import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Skeleton } from '@/components/ui/skeleton';
import { clock } from '@/lib/format';
import { thumbnail } from '@/lib/media';
import { fileUrl } from '@/lib/rpc';
import { useT } from '@/lib/i18n';

const FRAMES = 8;

/** Mini filmstrip of a video with two handles: where the clip starts and where it ends. */
export function TrimEditor({ source, total, start, length, marks, onCommit }: { source: string; total: number; start: number; length: number; marks?: readonly { time: number; title: string }[]; onCommit: (start: number, length: number) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [frames, setFrames] = useState<(string | null)[]>(Array.from({ length: FRAMES }, () => null));
  const box = useRef<HTMLDivElement>(null);
  const [draft, setDraft] = useState<{ a: number; b: number } | null>(null);
  const drag = useRef<{ handle: 'a' | 'b' | 'move'; x: number; a: number; b: number } | null>(null);
  const a = draft?.a ?? start;
  const b = draft?.b ?? start + length;

  useEffect(() => {
    let cancelled = false;
    setFrames(Array.from({ length: FRAMES }, () => null));
    for (let i = 0; i < FRAMES; i++) {
      const at = ((i + 0.5) / FRAMES) * total;
      void thumbnail(source, 120, at)
        .then((p) => {
          if (!cancelled) {
            setFrames((prev) => prev.map((x, k) => (k === i ? p : x)));
          }
        })
        .catch(() => undefined);
    }
    return () => {
      cancelled = true;
    };
  }, [source, total]);

  const begin = (handle: 'a' | 'b' | 'move') => (e: React.PointerEvent): void => {
    e.stopPropagation();
    e.currentTarget.setPointerCapture(e.pointerId);
    drag.current = { handle, x: e.clientX, a, b };
  };
  const move = (e: React.PointerEvent): void => {
    const d = drag.current;
    const r = box.current?.getBoundingClientRect();
    if (!d || !r) {
      return;
    }
    const dt = ((e.clientX - d.x) / r.width) * total;
    const min = 0.5;
    if (d.handle === 'a') {
      setDraft({ a: Math.min(Math.max(0, d.a + dt), d.b - min), b: d.b });
    } else if (d.handle === 'b') {
      setDraft({ a: d.a, b: Math.max(Math.min(total, d.b + dt), d.a + min) });
    } else {
      const len = d.b - d.a;
      const na = Math.min(Math.max(0, d.a + dt), total - len);
      setDraft({ a: na, b: na + len });
    }
  };
  const end = (): void => {
    if (draft) {
      onCommit(draft.a, draft.b - draft.a);
    }
    drag.current = null;
    setDraft(null);
  };

  return (
    <div className="space-y-2">
      <div ref={box} className="relative h-14 touch-none select-none overflow-hidden rounded-lg bg-raised ring-1 ring-border" onPointerMove={move} onPointerUp={end} onPointerCancel={end}>
        <div className="absolute inset-0 flex">
          {frames.map((frame, i) => (
            <div key={i} className="h-full flex-1 bg-raised">
              {frame ? <img src={fileUrl(frame)} alt="" className="size-full object-cover" draggable={false} /> : <Skeleton className="size-full rounded-none" />}
            </div>
          ))}
        </div>
        <div className="pointer-events-none absolute inset-y-0 left-0 bg-black/65" style={{ width: `${(a / total) * 100}%` }} />
        <div className="pointer-events-none absolute inset-y-0 right-0 bg-black/65" style={{ width: `${(1 - b / total) * 100}%` }} />
        <div className="absolute inset-y-0 cursor-grab border-y-2 border-accent" style={{ left: `${(a / total) * 100}%`, width: `${((b - a) / total) * 100}%` }} onPointerDown={begin('move')}>
          <span role="slider" tabIndex={0} aria-label={t('inspector.trim.starts')} aria-valuenow={Math.round(a)} onPointerDown={begin('a')} className="absolute -left-0.5 inset-y-0 w-2.5 cursor-ew-resize rounded-l bg-accent" />
          <span role="slider" tabIndex={0} aria-label={t('inspector.trim.ends')} aria-valuenow={Math.round(b)} onPointerDown={begin('b')} className="absolute -right-0.5 inset-y-0 w-2.5 cursor-ew-resize rounded-r bg-accent" />
        </div>
        {marks?.map((m) => <span key={m.time} aria-hidden="true" className="pointer-events-none absolute inset-y-0 w-0.5 -translate-x-1/2 bg-accent-text shadow-[0_0_0_1px_rgb(0_0_0/0.5)]" style={{ left: `${(m.time / total) * 100}%` }} />)}
      </div>
      <p className="text-xs text-muted-foreground tabular">
        {t('inspector.trim.summary', { from: clock(a), to: clock(b), length: f.number(b - a, 1), total: f.number(total, 1) })}
      </p>
    </div>
  );
}
