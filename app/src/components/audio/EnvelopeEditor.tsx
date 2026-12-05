import * as React from 'react';
import { useRef, useState } from 'react';
import { addPoint, sortedPoints } from '@/lib/audio';
import { useT } from '@/lib/i18n';
import type { VolumePoint } from '@/lib/types';

const W = 300;
const H = 84;
const MAX_GAIN = 1.5;

const xOf = (t: number, length: number): number => (t / Math.max(0.01, length)) * W;
const yOf = (g: number): number => H - (Math.min(MAX_GAIN, g) / MAX_GAIN) * H;

/** Volume curve of a clip: click to add a point, drag to move it, double-click to remove it. */
export function EnvelopeEditor({ points, length, onChange }: { points: VolumePoint[]; length: number; onChange: (points: VolumePoint[]) => void }): React.JSX.Element {
  const { t: tr } = useT();
  const svg = useRef<SVGSVGElement>(null);
  const [drag, setDrag] = useState<{ index: number; points: VolumePoint[] } | null>(null);
  const shown = drag ? drag.points : sortedPoints(points);

  const local = (e: React.PointerEvent): { t: number; g: number } => {
    const r = svg.current!.getBoundingClientRect();
    return { t: ((e.clientX - r.left) / r.width) * length, g: (1 - (e.clientY - r.top) / r.height) * MAX_GAIN };
  };

  const path = shown.length >= 2 ? shown.map((p, i) => `${i === 0 ? 'M' : 'L'}${xOf(p.time, length).toFixed(1)},${yOf(p.gain).toFixed(1)}`).join(' ') : `M0,${yOf(1)} L${W},${yOf(1)}`;

  return (
    <div className="space-y-1.5">
      <svg
        ref={svg}
        viewBox={`0 0 ${W} ${H}`}
        role="img"
        aria-label={tr('audio.envelope.aria')}
        className="h-[84px] w-full touch-none select-none rounded-lg bg-raised"
        onPointerDown={(e) => {
          if ((e.target as Element).tagName === 'circle') {
            return;
          }
          const { t, g } = local(e);
          onChange(addPoint(points, t, g, length));
        }}
        onPointerMove={(e) => {
          if (!drag) {
            return;
          }
          const { t, g } = local(e);
          const next = drag.points.map((p, i) => (i === drag.index ? { time: Math.round(Math.min(length, Math.max(0, t)) * 100) / 100, gain: Math.round(Math.min(2, Math.max(0, g)) * 100) / 100 } : p));
          setDrag({ ...drag, points: next });
        }}
        onPointerUp={() => {
          if (drag) {
            onChange([...drag.points].sort((a, b) => a.time - b.time));
            setDrag(null);
          }
        }}
      >
        <line x1={0} x2={W} y1={yOf(1)} y2={yOf(1)} stroke="currentColor" strokeOpacity={0.18} strokeDasharray="3 4" />
        <path d={path} fill="none" stroke="var(--accent)" strokeWidth={2} strokeLinejoin="round" />
        {shown.map((p, i) => (
          <circle
            key={i}
            cx={xOf(p.time, length)}
            cy={yOf(p.gain)}
            r={6}
            fill="var(--accent)"
            stroke="var(--surface)"
            strokeWidth={2}
            className="cursor-grab"
            onPointerDown={(e) => {
              e.stopPropagation();
              (e.target as Element).setPointerCapture(e.pointerId);
              setDrag({ index: i, points: sortedPoints(points) });
            }}
            onDoubleClick={() => onChange(sortedPoints(points).filter((_, k) => k !== i))}
          />
        ))}
      </svg>
      <div className="flex items-center justify-between text-xs text-muted-foreground">
        <span>{shown.length >= 2 ? tr('audio.envelope.addPoints') : tr('audio.envelope.firstPoint')}</span>
        {points.length > 0 ? (
          <button type="button" className="rounded px-1.5 py-0.5 hover:bg-raised hover:text-foreground" onClick={() => onChange([])}>
            {tr('audio.envelope.clear')}
          </button>
        ) : null}
      </div>
    </div>
  );
}
