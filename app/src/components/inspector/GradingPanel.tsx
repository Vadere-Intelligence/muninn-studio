import type { ColorGrading, GradeWheel } from 'muninn-renderer';
import * as React from 'react';
import { useRef } from 'react';
import { SliderRow } from '@/components/inspector/DevelopParts';
import { Slider } from '@/components/ui/slider';
import { useT } from '@/lib/i18n';
import { GRADE_ZONES, setWheel, wheelFromPoint, type GradeZone } from '@/lib/develop';

const WHEEL = 84;

function Wheel({ label, wheel, onLive, onCommit }: { label: string; wheel: GradeWheel | null | undefined; onLive: (patch: Partial<GradeWheel>) => void; onCommit: (patch: Partial<GradeWheel>) => void }): React.JSX.Element {
  const { t, f } = useT();
  const box = useRef<HTMLDivElement>(null);
  const down = useRef(false);
  const hue = wheel?.hue ?? 0;
  const sat = wheel?.sat ?? 0;
  const lum = wheel?.lum ?? 0;
  const at = (e: React.PointerEvent): Partial<GradeWheel> => {
    const r = box.current?.getBoundingClientRect();
    if (!r) {
      return {};
    }
    return wheelFromPoint(e.clientX - (r.left + r.width / 2), e.clientY - (r.top + r.height / 2), r.width / 2);
  };
  const rad = ((hue - 90) * Math.PI) / 180;
  return (
    <div className="flex min-w-0 flex-col items-center gap-1">
      <span className="text-xs font-medium text-muted-foreground">{label}</span>
      <div
        ref={box}
        role="slider"
        aria-label={t('inspector.grading.wheelOf', { name: label.toLowerCase() })}
        aria-valuetext={sat === 0 ? t('inspector.grading.noColour') : t('inspector.grading.wheelValue', { hue: f.number(hue, 0), sat: f.number(Math.round(sat * 100), 0) })}
        aria-valuenow={Math.round(sat * 100)}
        className="relative cursor-crosshair touch-none rounded-full ring-1 ring-border"
        style={{ width: WHEEL, height: WHEEL, background: 'radial-gradient(circle, #8a8a8a 0%, rgba(138,138,138,0) 72%), conic-gradient(from 0deg, #f00, #ff0, #0f0, #0ff, #00f, #f0f, #f00)' }}
        onPointerDown={(e) => {
          e.currentTarget.setPointerCapture(e.pointerId);
          down.current = true;
          onLive(at(e));
        }}
        onPointerMove={(e) => down.current && onLive(at(e))}
        onPointerUp={(e) => {
          down.current = false;
          onCommit(at(e));
        }}
        onDoubleClick={() => onCommit({ hue: 0, sat: 0 })}
        title={t('inspector.grading.clearColour')}
        data-testid={`wheel-${label}`}
      >
        <span className="absolute size-3.5 -translate-x-1/2 -translate-y-1/2 rounded-full border-2 border-white shadow ring-1 ring-black/40" style={{ left: WHEEL / 2 + Math.cos(rad) * sat * (WHEEL / 2), top: WHEEL / 2 + Math.sin(rad) * sat * (WHEEL / 2) }} />
      </div>
      <Slider aria-label={t('inspector.grading.lumOf', { name: label.toLowerCase() })} className="w-full" min={-1} max={1} step={0.02} value={[lum]} onValueChange={([v]) => v !== undefined && onLive({ lum: v })} onValueCommit={([v]) => v !== undefined && onCommit({ lum: v })} />
    </div>
  );
}

/** Colour grading wheels for shadows, midtones, highlights and the whole picture, plus how much the zones blend and where they split. */
export function GradingPanel({ grading, onLive, onCommit }: { grading: ColorGrading | null | undefined; onLive: (g: ColorGrading | null) => void; onCommit: (g: ColorGrading | null) => void }): React.JSX.Element {
  const { t } = useT();
  const patchZone = (zone: GradeZone, patch: Partial<GradeWheel>): ColorGrading | null => setWheel(grading, zone, patch);
  const patchRoot = (patch: Partial<ColorGrading>): ColorGrading | null => {
    const base = { ...(grading ?? {}), ...patch };
    // Keep a lone blending / balance change alive only when some wheel is set (the model drops a grading with no wheel).
    return setWheel(base, 'global', base.global ?? {});
  };
  return (
    <div className="space-y-3" data-testid="grading-panel">
      <div className="grid grid-cols-2 gap-x-4 gap-y-3 sm:grid-cols-4">
        {GRADE_ZONES.map((z) => (
          <Wheel key={z.id} label={z.label} wheel={grading?.[z.id]} onLive={(p) => onLive(patchZone(z.id, p))} onCommit={(p) => onCommit(patchZone(z.id, p))} />
        ))}
      </div>
      <SliderRow label={t('inspector.grading.blending')} value={grading?.blending ?? 0.5} min={0} max={1} step={0.02} zero={0.5} format={(v) => `${Math.round(v * 100)}`} onLive={(v) => onLive(patchRoot({ blending: v }))} onCommit={(v) => onCommit(patchRoot({ blending: v }))} />
      <SliderRow label={t('inspector.grading.balance')} value={grading?.balance ?? 0} min={-1} max={1} step={0.02} onLive={(v) => onLive(patchRoot({ balance: v }))} onCommit={(v) => onCommit(patchRoot({ balance: v }))} />
    </div>
  );
}
