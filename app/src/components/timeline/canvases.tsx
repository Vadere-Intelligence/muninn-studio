import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { waveform, type Wave } from '@/components/MusicLane';
import { rulerStep } from '@/lib/timeline';

/** Width of the label column that stays on the left while the tracks scroll. */
export const LABEL = 112;

/** Resolves `var(--x)` (canvas cannot) and plain colours to something fillStyle takes. */
export function cssColor(value: string): string {
  const m = value.match(/^var\((--[\w-]+)\)$/);
  if (!m) {
    return value;
  }
  return getComputedStyle(document.documentElement).getPropertyValue(m[1]!).trim() || '#35c4ce';
}

/** Redraws when the scroller scrolls or resizes, and when the theme changes (one frame at most per change). */
function useRedraw(scroller: React.RefObject<HTMLDivElement | null>, draw: () => void): void {
  const frame = useRef(0);
  const drawRef = useRef(draw);
  drawRef.current = draw;
  const [, bump] = useState(0);
  const schedule = useCallback(() => {
    cancelAnimationFrame(frame.current);
    frame.current = requestAnimationFrame(() => drawRef.current());
  }, []);
  useEffect(() => {
    const el = scroller.current;
    if (!el) {
      return;
    }
    el.addEventListener('scroll', schedule, { passive: true });
    const ro = new ResizeObserver(() => {
      bump((n) => n + 1);
      schedule();
    });
    ro.observe(el);
    const mo = new MutationObserver(schedule);
    mo.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme', 'class'] });
    return () => {
      el.removeEventListener('scroll', schedule);
      ro.disconnect();
      mo.disconnect();
      cancelAnimationFrame(frame.current);
    };
  }, [scroller, schedule]);
  useEffect(() => {
    schedule();
  });
}

function prepare(canvas: HTMLCanvasElement, width: number, height: number): CanvasRenderingContext2D | null {
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  const w = Math.max(1, Math.round(width * dpr));
  const h = Math.max(1, Math.round(height * dpr));
  if (canvas.width !== w || canvas.height !== h) {
    canvas.width = w;
    canvas.height = h;
  }
  const ctx = canvas.getContext('2d');
  if (!ctx) {
    return null;
  }
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, width, height);
  return ctx;
}

export interface WaveItem {
  key: string;
  start: number;
  end: number;
  file: string;
  /** Seconds into the file where the piece begins and how many seconds of the file it plays. */
  from: number;
  span: number;
  color: string;
  muted?: boolean;
}

const waveCache = new Map<string, Wave>();

/** All waveforms of one lane on a single canvas as wide as the visible area (it sticks to the left while the lane scrolls). */
export function WaveCanvas({ items, pps, scroller, height, viewWidth }: { items: WaveItem[]; pps: number; viewWidth: number; scroller: React.RefObject<HTMLDivElement | null>; height: number }): React.JSX.Element {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [loaded, setLoaded] = useState(0);
  const files = [...new Set(items.map((i) => i.file))].join('|');

  useEffect(() => {
    let alive = true;
    for (const file of files.split('|').filter(Boolean)) {
      if (!waveCache.has(file)) {
        void waveform(file)
          .then((w) => {
            waveCache.set(file, w);
            if (alive) {
              setLoaded((n) => n + 1);
            }
          })
          .catch(() => undefined);
      }
    }
    return () => {
      alive = false;
    };
  }, [files]);

  const draw = (): void => {
    const el = scroller.current;
    const c = canvas.current;
    if (!el || !c) {
      return;
    }
    const width = Math.max(1, el.clientWidth - LABEL);
    const ctx = prepare(c, width, height);
    if (!ctx) {
      return;
    }
    const left = el.scrollLeft;
    const t0 = left / pps;
    const t1 = (left + width) / pps;
    for (const it of items) {
      if (it.end < t0 || it.start > t1) {
        continue;
      }
      const wave = waveCache.get(it.file);
      if (!wave) {
        // still being read: a quiet line says that the sound is there
        ctx.fillStyle = cssColor(it.color);
        ctx.globalAlpha = 0.25;
        const x = Math.max(0, it.start * pps - left);
        ctx.fillRect(x, height / 2 - 1, Math.max(0, Math.min(width, it.end * pps - left) - x), 2);
        continue;
      }
      if (wave.peaks.length === 0 || wave.duration <= 0) {
        continue;
      }
      ctx.fillStyle = cssColor(it.color);
      ctx.globalAlpha = it.muted ? 0.25 : 0.75;
      const x0 = Math.max(0, Math.floor(it.start * pps - left));
      const x1 = Math.min(width, Math.ceil(it.end * pps - left));
      const mid = height / 2;
      for (let x = x0; x < x1; x += 2) {
        const f = (x + left) / pps;
        const local = (f - it.start) / Math.max(0.001, it.end - it.start);
        const at = it.from + local * it.span;
        const idx = Math.min(wave.peaks.length - 1, Math.max(0, Math.floor((at / wave.duration) * wave.peaks.length)));
        const peak = Math.min(1, wave.peaks[idx] ?? 0);
        const bh = Math.max(1.5, peak * (height - 8));
        ctx.fillRect(x, mid - bh / 2, 1.4, bh);
      }
    }
    ctx.globalAlpha = 1;
  };
  void loaded;
  useRedraw(scroller, draw);
  return <canvas ref={canvas} aria-hidden="true" className="pointer-events-none sticky z-0 block" style={{ left: LABEL, height, marginBottom: -height, width: Math.max(1, viewWidth - LABEL) }} />;
}

/** The time ruler: labelled marks and quiet ones between them, drawn for the visible stretch only. */
export function RulerCanvas({ pps, duration, scroller, height, viewWidth }: { viewWidth: number; pps: number; duration: number; scroller: React.RefObject<HTMLDivElement | null>; height: number }): React.JSX.Element {
  const canvas = useRef<HTMLCanvasElement>(null);
  const draw = (): void => {
    const el = scroller.current;
    const c = canvas.current;
    if (!el || !c) {
      return;
    }
    const width = Math.max(1, el.clientWidth - LABEL);
    const ctx = prepare(c, width, height);
    if (!ctx) {
      return;
    }
    const left = el.scrollLeft;
    const { major, minor } = rulerStep(pps);
    const t0 = Math.max(0, Math.floor(left / pps / minor) * minor);
    const t1 = Math.min(duration + major, (left + width) / pps);
    const fg = cssColor('var(--muted-foreground)');
    ctx.fillStyle = fg;
    ctx.strokeStyle = fg;
    ctx.font = '500 10.5px "Space Grotesk Variable", system-ui, sans-serif';
    ctx.textBaseline = 'top';
    ctx.lineWidth = 1;
    for (let k = Math.round(t0 / minor); k * minor <= t1; k++) {
      const t = k * minor;
      const x = Math.round(t * pps - left) + 0.5;
      const isMajor = Math.abs(t / major - Math.round(t / major)) < 1e-6;
      ctx.globalAlpha = isMajor ? 0.9 : 0.4;
      ctx.beginPath();
      ctx.moveTo(x, height - (isMajor ? 9 : 4));
      ctx.lineTo(x, height);
      ctx.stroke();
      if (isMajor) {
        ctx.globalAlpha = 0.85;
        const s = Math.round(t * 100) / 100;
        const m = Math.floor(s / 60);
        const sec = s - m * 60;
        const text = major < 1 ? `${m}:${sec.toFixed(1).padStart(4, '0')}` : `${m}:${String(Math.round(sec)).padStart(2, '0')}`;
        ctx.fillText(text, x + 4, 3);
      }
    }
    ctx.globalAlpha = 1;
  };
  useRedraw(scroller, draw);
  return <canvas ref={canvas} aria-hidden="true" className="pointer-events-none sticky z-0 block" style={{ left: LABEL, height, marginBottom: -height, width: Math.max(1, viewWidth - LABEL) }} />;
}
