import * as React from 'react';
import { useRef, useState } from 'react';
import type { SpeedKey } from '@/lib/clipSpeed';
import { speedName } from '@/lib/video';
import { cn } from '@/lib/utils';
import { useT } from '@/lib/i18n';

const W = 300;
const H = 104;
const PAD = 12;
const LOW = 0.25;
const HIGH = 4;
const MAX_KEYS = 4;

const xOf = (at: number): number => PAD + at * (W - PAD * 2);
const yOf = (speed: number): number => H - PAD - (Math.log2(Math.min(HIGH, Math.max(LOW, speed)) / LOW) / Math.log2(HIGH / LOW)) * (H - PAD * 2);
const atOf = (x: number): number => Math.min(1, Math.max(0, (x - PAD) / (W - PAD * 2)));
const speedAt = (y: number): number => {
  const k = Math.min(1, Math.max(0, (H - PAD - y) / (H - PAD * 2)));
  const raw = LOW * Math.pow(HIGH / LOW, k);
  // Snaps to the usual speeds near them, so "normal" is easy to hit.
  const near = [0.25, 0.5, 1, 2, 4].find((s) => Math.abs(Math.log2(raw / s)) < 0.12);
  return Math.round((near ?? raw) * 100) / 100;
};

/**
 * The speed curve of a scene: time along, speed up (log scale, 0,25× to 4×, the line of normal speed dotted).
 * Drag a point; click an empty spot to add one (up to four); double-click a point to take it away (two stay).
 */
export function RampEditor({ keys, onChange }: { keys: SpeedKey[]; onChange: (keys: SpeedKey[]) => void }): React.JSX.Element {
  const { t } = useT();
  const svg = useRef<SVGSVGElement>(null);
  const [draft, setDraft] = useState<SpeedKey[] | null>(null);
  const [active, setActive] = useState<number | null>(null);
  const shown = draft ?? keys;
  const drag = useRef<number | null>(null);

  const local = (e: React.PointerEvent | React.MouseEvent): { x: number; y: number } => {
    const r = svg.current!.getBoundingClientRect();
    return { x: ((e.clientX - r.left) / r.width) * W, y: ((e.clientY - r.top) / r.height) * H };
  };
  const path = shown.map((k, i) => `${i === 0 ? 'M' : 'L'}${xOf(k.at).toFixed(1)},${yOf(k.speed).toFixed(1)}`).join(' ');
  const area = `${path} L${xOf(1)},${H - PAD} L${xOf(0)},${H - PAD} Z`;

  const begin = (i: number) => (e: React.PointerEvent): void => {
    e.stopPropagation();
    (e.currentTarget as Element).setPointerCapture(e.pointerId);
    drag.current = i;
    setActive(i);
    setDraft(keys);
  };
  const move = (e: React.PointerEvent): void => {
    const i = drag.current;
    if (i === null || !draft) {
      return;
    }
    const p = local(e);
    const last = draft.length - 1;
    const lo = i === 0 ? 0 : draft[i - 1]!.at + 0.04;
    const hi = i === last ? 1 : draft[i + 1]!.at - 0.04;
    const at = i === 0 ? 0 : i === last ? 1 : Math.min(hi, Math.max(lo, atOf(p.x)));
    setDraft(draft.map((k, n) => (n === i ? { at, speed: speedAt(p.y) } : k)));
  };
  const end = (): void => {
    if (drag.current !== null && draft) {
      onChange(draft);
    }
    drag.current = null;
    setDraft(null);
  };
  const add = (e: React.MouseEvent): void => {
    if (keys.length >= MAX_KEYS) {
      return;
    }
    const p = local(e);
    const at = atOf(p.x);
    if (keys.some((k) => Math.abs(k.at - at) < 0.06)) {
      return;
    }
    const next = [...keys, { at, speed: speedAt(p.y) }].sort((a, b) => a.at - b.at);
    onChange(next);
  };
  const remove = (i: number) => (e: React.MouseEvent): void => {
    e.stopPropagation();
    if (keys.length > 2 && i > 0 && i < keys.length - 1) {
      onChange(keys.filter((_, n) => n !== i));
    }
  };

  const focus = active !== null ? shown[active] : null;
  return (
    <div data-testid="ramp-editor">
      <svg
        ref={svg}
        viewBox={`0 0 ${W} ${H}`}
        className="h-[104px] w-full touch-none select-none rounded-lg bg-background/60 ring-1 ring-border"
        role="group"
        aria-label={t('inspector.ramp.curve')}
        onPointerMove={move}
        onPointerUp={end}
        onPointerCancel={end}
        onClick={add}
      >
        <line x1={PAD} x2={W - PAD} y1={yOf(1)} y2={yOf(1)} className="stroke-muted-foreground/50" strokeDasharray="3 4" />
        <text x={W - PAD} y={yOf(1) - 4} textAnchor="end" className="fill-muted-foreground text-[9px]">
          {t('inspector.ramp.normal')}
        </text>
        <path d={area} className="fill-accent/15" />
        <path d={path} className="fill-none stroke-accent" strokeWidth={2} strokeLinejoin="round" />
        {shown.map((k, i) => (
          <circle
            key={i}
            cx={xOf(k.at)}
            cy={yOf(k.speed)}
            r={active === i ? 7 : 6}
            tabIndex={0}
            role="slider"
            aria-label={t('inspector.ramp.point', { index: i + 1 })}
            aria-valuemin={LOW}
            aria-valuemax={HIGH}
            aria-valuenow={k.speed}
            aria-valuetext={speedName(k.speed).factor || t('inspector.ramp.normal')}
            className={cn('cursor-grab fill-background stroke-accent active:cursor-grabbing', active === i && 'stroke-[3]')}
            strokeWidth={2}
            onPointerDown={begin(i)}
            onDoubleClick={remove(i)}
            onClick={(e) => e.stopPropagation()}
            onKeyDown={(e) => {
              const step = e.key === 'ArrowUp' ? 1.25 : e.key === 'ArrowDown' ? 0.8 : 0;
              if (step) {
                e.preventDefault();
                onChange(keys.map((q, n) => (n === i ? { ...q, speed: Math.round(Math.min(HIGH, Math.max(LOW, q.speed * step)) * 100) / 100 } : q)));
              }
            }}
          />
        ))}
      </svg>
      <div className="mt-1 flex justify-between text-[11px] text-muted-foreground">
        <span>{t('inspector.ramp.start')}</span>
        <span className="tabular text-accent-text">{focus ? speedName(focus.speed).factor || t('inspector.ramp.normal') : t('inspector.ramp.hint')}</span>
        <span>{t('inspector.ramp.end')}</span>
      </div>
    </div>
  );
}
