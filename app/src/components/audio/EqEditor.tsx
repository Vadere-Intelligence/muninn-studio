import { ChevronDown, RotateCcw } from 'lucide-react';
import * as React from 'react';
import { useRef, useState } from 'react';
import { useAudioTools } from '@/components/audio/useVoices';
import { Button } from '@/components/ui/button';
import { Select } from '@/components/ui/select';
import { eqGainAt, eqIsFlat, EQ_RANGE_DB, freqToX, fullEq, moveEqHandle, setBandQ, xToFreq, type EqHandle } from '@/lib/eq';
import { f as fmt, t, useT } from '@/lib/i18n';
import type { AudioEq } from '@/lib/types';
import { cn } from '@/lib/utils';

const NO_PRESET = '__none';
const W = 320;
const H = 132;
const PAD_X = 10;
const PAD_Y = 10;
const GRID_HZ = [100, 1000, 10000];

const xOf = (freq: number): number => PAD_X + freqToX(freq) * (W - PAD_X * 2);
const yOf = (db: number): number => PAD_Y + ((EQ_RANGE_DB - db) / (EQ_RANGE_DB * 2)) * (H - PAD_Y * 2);

const HANDLES: { id: EqHandle; name: 'audio.eq.low' | 'audio.eq.band1' | 'audio.eq.band2' | 'audio.eq.band3' | 'audio.eq.high' }[] = [
  { id: 'low', name: 'audio.eq.low' },
  { id: 0, name: 'audio.eq.band1' },
  { id: 1, name: 'audio.eq.band2' },
  { id: 2, name: 'audio.eq.band3' },
  { id: 'high', name: 'audio.eq.high' },
];

function handleValues(eq: AudioEq, id: EqHandle): { freq: number; gain: number } {
  if (id === 'low') {
    return { freq: eq.lowFreq, gain: eq.lowGain };
  }
  if (id === 'high') {
    return { freq: eq.highFreq, gain: eq.highGain };
  }
  const b = eq.bands[id]!;
  return { freq: b.freq, gain: b.gain };
}

const hz = (v: number): string => (v >= 1000 ? t('audio.eq.khz', { value: fmt.number(v / 1000, 1) }) : t('audio.eq.hz', { value: fmt.number(Math.round(v), 0) }));
const db = (v: number): string => t('audio.eq.db', { value: `${v > 0 ? '+' : ''}${fmt.number(v, 1)}` });

/** Free equaliser: a curve with five handles (low shelf, three bands, high shelf) and quick settings. Changes are committed when the handle is released. */
export function EqEditor({ eq, onChange }: { eq: AudioEq | null | undefined; onChange: (eq: AudioEq | null) => void }): React.JSX.Element {
  const { t: tr } = useT();
  const tools = useAudioTools();
  const [draft, setDraft] = useState<AudioEq | null>(null);
  const [selected, setSelected] = useState<EqHandle>(1);
  const [manual, setManual] = useState(false);
  const svg = useRef<SVGSVGElement | null>(null);
  const shown = draft ?? fullEq(eq);
  const flat = eqIsFlat(eq);
  const presets = (tools?.presets ?? []).filter((p) => p.eq);

  // A flat curve is kept (the backend adds no filter for it), so a handle moved along 0 dB keeps its place.
  const commit = (next: AudioEq): void => onChange(next);

  const points = Array.from({ length: 97 }, (_, i) => {
    const f = Math.pow(1000, i / 96) * 20;
    return `${xOf(f).toFixed(1)},${yOf(Math.max(-EQ_RANGE_DB, Math.min(EQ_RANGE_DB, eqGainAt(shown, f)))).toFixed(1)}`;
  }).join(' ');

  const pointerTo = (e: React.PointerEvent): { freq: number; gain: number } => {
    const box = svg.current!.getBoundingClientRect();
    const x = ((e.clientX - box.left) / box.width) * W;
    const y = ((e.clientY - box.top) / box.height) * H;
    return { freq: xToFreq((x - PAD_X) / (W - PAD_X * 2)), gain: EQ_RANGE_DB - ((y - PAD_Y) / (H - PAD_Y * 2)) * EQ_RANGE_DB * 2 };
  };

  const selectedValues = handleValues(fullEq(draft ?? eq), selected);
  const full = fullEq(draft ?? eq);

  return (
    <div className="space-y-3" data-testid="eq-editor">
      <div className="flex items-center gap-2">
        <Select<string>
          label={tr('audio.eq.presetLabel')}
          className="min-w-0 flex-1"
          value={NO_PRESET}
          onChange={(v) => {
            const preset = presets.find((p) => p.id === v);
            if (preset?.eq) {
              commit(fullEq(preset.eq));
            }
          }}
          options={[{ value: NO_PRESET, label: tr('audio.eq.presetNone') }, ...presets.map((p) => ({ value: p.id, label: p.label }))]}
        />
        <Button variant="ghost" disabled={flat} onClick={() => onChange(null)} aria-label={tr('audio.eq.resetAria')}>
          <RotateCcw /> {tr('common.remove')}
        </Button>
      </div>
      <Button variant="ghost" aria-expanded={manual} onClick={() => setManual((m) => !m)} className="-ml-2">
        <ChevronDown className={cn('transition-transform duration-200 motion-reduce:transition-none', manual ? 'rotate-180' : '')} /> {tr('audio.eq.manual')}
      </Button>
      {manual ? (
        <div className="space-y-3">
        <svg
          ref={svg}
          viewBox={`0 0 ${W} ${H}`}
          role="group"
          aria-label={tr('audio.eq.curveAria')}
          className="w-full touch-none select-none rounded-xl bg-raised"
          onPointerMove={(e) => {
            if (e.buttons === 1 && draft) {
              const p = pointerTo(e);
              setDraft(moveEqHandle(draft, selected, p.freq, p.gain));
            }
          }}
          onPointerUp={() => {
            if (draft) {
              commit(draft);
              setDraft(null);
            }
          }}
          onPointerLeave={() => {
            if (draft) {
              commit(draft);
              setDraft(null);
            }
          }}
        >
          {[-6, 0, 6].map((v) => (
            <line key={v} x1={PAD_X} x2={W - PAD_X} y1={yOf(v)} y2={yOf(v)} stroke="currentColor" strokeWidth={v === 0 ? 1 : 0.5} className="text-border" strokeDasharray={v === 0 ? undefined : '3 3'} />
          ))}
          {GRID_HZ.map((f) => (
            <g key={f}>
              <line x1={xOf(f)} x2={xOf(f)} y1={PAD_Y} y2={H - PAD_Y} stroke="currentColor" strokeWidth={0.5} className="text-border" strokeDasharray="3 3" />
              <text x={xOf(f) + 3} y={H - 2} className="fill-muted-foreground" fontSize={8}>
                {f >= 1000 ? `${f / 1000} k` : f}
              </text>
            </g>
          ))}
          <polyline points={points} fill="none" stroke="var(--accent)" strokeWidth={2} strokeLinejoin="round" />
          {HANDLES.map((h) => {
            const v = handleValues(full, h.id);
            const on = selected === h.id;
            return (
              <circle
                key={String(h.id)}
                cx={xOf(v.freq)}
                cy={yOf(Math.max(-EQ_RANGE_DB, Math.min(EQ_RANGE_DB, v.gain)))}
                r={on ? 7 : 6}
                role="slider"
                tabIndex={0}
                aria-label={tr('audio.eq.handleAria', { name: tr(h.name), freq: hz(v.freq), gain: db(v.gain) })}
                aria-valuemin={-EQ_RANGE_DB}
                aria-valuemax={EQ_RANGE_DB}
                aria-valuenow={v.gain}
                className={cn('cursor-grab fill-surface stroke-accent outline-none focus-visible:stroke-foreground', on ? 'stroke-[3]' : 'stroke-2')}
                onPointerDown={(e) => {
                  (e.target as Element).setPointerCapture?.(e.pointerId);
                  setSelected(h.id);
                  setDraft(full);
                }}
                onFocus={() => setSelected(h.id)}
                onKeyDown={(e) => {
                  const step = e.shiftKey ? 3 : 1;
                  const gain = e.key === 'ArrowUp' ? v.gain + step : e.key === 'ArrowDown' ? v.gain - step : v.gain;
                  const freq = e.key === 'ArrowRight' ? v.freq * 1.12 : e.key === 'ArrowLeft' ? v.freq / 1.12 : v.freq;
                  if (gain !== v.gain || freq !== v.freq) {
                    e.preventDefault();
                    commit(moveEqHandle(full, h.id, freq, gain));
                  }
                }}
              />
            );
          })}
        </svg>
        <p className="text-xs font-medium" aria-live="polite">
          {tr(HANDLES.find((h) => h.id === selected)!.name)} · {hz(selectedValues.freq)} · {db(selectedValues.gain)}
        </p>
        <div className="grid grid-cols-3 gap-2 text-xs">
          <label className="space-y-1 text-muted-foreground">
            <span className="block">{tr('audio.eq.frequency')}</span>
            <input
              type="number"
              min={20}
              max={16000}
              step={10}
              value={Math.round(selectedValues.freq)}
              aria-label={tr('audio.eq.frequencyAria')}
              onChange={(e) => commit(moveEqHandle(full, selected, Number(e.target.value) || selectedValues.freq, selectedValues.gain))}
              className="h-10 w-full rounded-md border border-border bg-surface px-2 tabular text-foreground"
            />
          </label>
          <label className="space-y-1 text-muted-foreground">
            <span className="block">{tr('audio.eq.gain')}</span>
            <input
              type="number"
              min={-EQ_RANGE_DB}
              max={EQ_RANGE_DB}
              step={0.5}
              value={selectedValues.gain}
              aria-label={tr('audio.eq.gainAria')}
              onChange={(e) => commit(moveEqHandle(full, selected, selectedValues.freq, Number(e.target.value) || 0))}
              className="h-10 w-full rounded-md border border-border bg-surface px-2 tabular text-foreground"
            />
          </label>
          <label className={cn('space-y-1 text-muted-foreground', typeof selected !== 'number' && 'opacity-40')}>
            <span className="block">{tr('audio.eq.width')}</span>
            <input
              type="number"
              min={0.3}
              max={4}
              step={0.1}
              disabled={typeof selected !== 'number'}
              value={typeof selected === 'number' ? full.bands[selected]!.q : 1}
              aria-label={tr('audio.eq.widthAria')}
              onChange={(e) => typeof selected === 'number' && commit(setBandQ(full, selected, Number(e.target.value) || 1))}
              className="h-10 w-full rounded-md border border-border bg-surface px-2 tabular text-foreground"
            />
          </label>
        </div>
        </div>
      ) : null}
    </div>
  );
}
