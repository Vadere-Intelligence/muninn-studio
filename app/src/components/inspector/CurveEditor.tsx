import { CURVE_PRESETS, curveEvaluator, type CurvePoint, type ToneCurve } from 'muninn-renderer';
import * as React from 'react';
import { useRef, useState } from 'react';
import { Segmented } from '@/components/ui/segmented';
import { addCurvePoint, CURVE_CHANNELS, curvePoints, moveCurvePoint, removeCurvePoint, withCurveChannel, type CurveChannel } from '@/lib/develop';
import { cn } from '@/lib/utils';
import { useT } from '@/lib/i18n';
import { dataLabel } from '@/lib/dataLabels';

const SIZE = 240;
const PAD = 8;
const STROKE: Record<CurveChannel, string> = { master: 'var(--foreground)', red: '#e5484d', green: '#46a758', blue: '#3e63dd' };

/**
 * Tone curve: RGB master plus one curve per channel. Click on the line to add a point, drag to move it, double click to remove it.
 * The curve drawn is the very spline the renderer builds the lookup table from.
 */
export function CurveEditor({ curve, onLive, onCommit }: { curve: ToneCurve | null | undefined; onLive: (c: ToneCurve | null) => void; onCommit: (c: ToneCurve | null) => void }): React.JSX.Element {
  const { t } = useT();
  const [channel, setChannel] = useState<CurveChannel>('master');
  const [drag, setDrag] = useState<{ index: number } | null>(null);
  const svg = useRef<SVGSVGElement>(null);
  const points = curvePoints(curve, channel);
  const last = useRef<CurvePoint[] | null>(null);

  const toCurve = (p: CurvePoint): { x: number; y: number } => ({ x: PAD + p.x * (SIZE - 2 * PAD), y: SIZE - PAD - p.y * (SIZE - 2 * PAD) });
  const fromEvent = (e: React.PointerEvent): CurvePoint => {
    const r = svg.current?.getBoundingClientRect();
    if (!r) {
      return { x: 0, y: 0 };
    }
    const sx = ((e.clientX - r.left) / r.width) * SIZE;
    const sy = ((e.clientY - r.top) / r.height) * SIZE;
    return { x: (sx - PAD) / (SIZE - 2 * PAD), y: 1 - (sy - PAD) / (SIZE - 2 * PAD) };
  };

  const f = curveEvaluator(points);
  const path = Array.from({ length: 65 }, (_, i) => {
    const x = i / 64;
    const p = toCurve({ x, y: f(x) });
    return `${i === 0 ? 'M' : 'L'}${p.x.toFixed(1)} ${p.y.toFixed(1)}`;
  }).join(' ');

  const begin = (e: React.PointerEvent<SVGSVGElement>): void => {
    const at = fromEvent(e);
    const tol = 12 / (SIZE - 2 * PAD);
    let index = points.findIndex((p) => Math.hypot(p.x - at.x, p.y - at.y) < tol);
    let next = points;
    if (index < 0) {
      const added = addCurvePoint(points, at.x, f(Math.min(1, Math.max(0, at.x))));
      next = added.points;
      index = added.index;
    }
    e.currentTarget.setPointerCapture(e.pointerId);
    last.current = next;
    setDrag({ index });
    onLive(withCurveChannel(curve, channel, next));
  };
  const move = (e: React.PointerEvent): void => {
    if (!drag || !last.current) {
      return;
    }
    const at = fromEvent(e);
    last.current = moveCurvePoint(last.current, drag.index, at.x, at.y);
    onLive(withCurveChannel(curve, channel, last.current));
  };
  const end = (): void => {
    if (drag && last.current) {
      onCommit(withCurveChannel(curve, channel, last.current));
    }
    last.current = null;
    setDrag(null);
  };
  const live = last.current ?? points;

  return (
    <div className="space-y-3" data-testid="curve-editor">
      <Segmented<CurveChannel> label={t('inspector.curve.channel')} value={channel} onChange={setChannel} options={CURVE_CHANNELS.map((c) => ({ value: c.id, label: c.label }))} fill />
      <svg
        ref={svg}
        viewBox={`0 0 ${SIZE} ${SIZE}`}
        className="mx-auto block aspect-square w-full max-w-[17rem] touch-none select-none rounded-xl bg-raised ring-1 ring-border"
        role="img"
        aria-label={t('inspector.curve.label')}
        onPointerDown={begin}
        onPointerMove={move}
        onPointerUp={end}
        onPointerCancel={end}
      >
        {[0.25, 0.5, 0.75].map((g) => (
          <g key={g} stroke="var(--border)" strokeWidth="1">
            <line x1={toCurve({ x: g, y: 0 }).x} y1={PAD} x2={toCurve({ x: g, y: 0 }).x} y2={SIZE - PAD} />
            <line x1={PAD} y1={toCurve({ x: 0, y: g }).y} x2={SIZE - PAD} y2={toCurve({ x: 0, y: g }).y} />
          </g>
        ))}
        <line x1={PAD} y1={SIZE - PAD} x2={SIZE - PAD} y2={PAD} stroke="var(--muted-foreground)" strokeOpacity="0.45" strokeDasharray="3 4" />
        <path d={path} fill="none" stroke={STROKE[channel]} strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round" />
        {live.map((p, i) => {
          const c = toCurve(p);
          return (
            <circle
              key={i}
              cx={c.x}
              cy={c.y}
              r={drag?.index === i ? 7 : 5.5}
              fill="var(--background)"
              stroke={STROKE[channel]}
              strokeWidth="2.5"
              className="cursor-grab"
              data-testid={`curve-point-${i}`}
              onDoubleClick={(e) => {
                e.stopPropagation();
                onCommit(withCurveChannel(curve, channel, removeCurvePoint(points, i)));
              }}
            />
          );
        })}
      </svg>
      <div className="flex flex-wrap gap-1.5" role="group" aria-label={t('inspector.curve.presets')}>
        {CURVE_PRESETS.map((p) => (
          <button
            key={p.id}
            type="button"
            onClick={() => onCommit(withCurveChannel(curve, 'master', p.id === 'linear' ? null : p.master))}
            className={cn('h-8 rounded-full bg-raised px-3 text-xs font-medium text-muted-foreground transition-colors hover:text-foreground')}
          >
            {dataLabel('curvePreset', p.id, p.label)}
          </button>
        ))}
      </div>
    </div>
  );
}
