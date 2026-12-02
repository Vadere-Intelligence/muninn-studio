import { Check, Dices, Trash2 } from 'lucide-react';
import { PARTICLE_STYLES, particleSpecOf, type OverlayItem, type ParticleSpec } from 'muninn-renderer';
import * as React from 'react';
import { Section, Shell } from '@/components/inspector/parts';
import { SliderRow } from '@/components/text/TextPanel';
import { Button } from '@/components/ui/button';
import { seconds1 } from '@/lib/edit';
import { overlayLabel, patchOverlay, removeOverlay } from '@/lib/overlay';
import type { Session } from '@/lib/session';
import { cn } from '@/lib/utils';

const pct = (v: number): string => `${Math.round(v * 100)} %`;

const COLOURS: { label: string; value: string | null }[] = [
  { label: 'Los de siempre', value: null },
  { label: 'Blanco', value: '#ffffff' },
  { label: 'Dorado', value: '#ffcf5c' },
  { label: 'Rosa', value: '#ff8fb1' },
  { label: 'Azul', value: '#7cc4ff' },
  { label: 'Verde', value: '#8fe388' },
  { label: 'Rojo', value: '#ff4d5a' },
];

export interface ParticlePanelProps {
  session: Session;
  item: OverlayItem;
  filmSeconds: number;
  onClose: () => void;
  onLive: (id: string, change: Partial<OverlayItem>) => void;
}

/** Snow, rain, confetti and the rest over the whole frame: what, how many, how fast, how big and which colour. */
export function ParticlePanel({ session, item, filmSeconds, onClose, onLive }: ParticlePanelProps): React.JSX.Element {
  const spec = particleSpecOf(item.source, item.particles);
  const edit = (change: Partial<OverlayItem>): void => session.edit((p) => patchOverlay(p, item.id, change), { kind: 'none' });
  const live = (change: Partial<ParticleSpec>): void => onLive(item.id, { particles: { ...spec, ...change } });
  const commit = (change: Partial<ParticleSpec>, source?: string): void => edit({ particles: { ...spec, ...change }, ...(source ? { source } : {}) });

  return (
    <Shell title={overlayLabel(item)} subtitle={PARTICLE_STYLES.find((s) => s.id === spec.style)?.label ?? ''} onClose={onClose}>
      <p className="-mt-2 text-xs text-muted-foreground">Cae, sube o flota por toda la imagen. Se ve igual en la vista previa y en el vídeo final.</p>

      <Section title="Qué cae">
        <div className="grid grid-cols-2 gap-1.5" role="group" aria-label="Tipo de partículas">
          {PARTICLE_STYLES.map((s) => (
            <button
              key={s.id}
              type="button"
              aria-pressed={spec.style === s.id}
              data-testid={`particles-${s.id}`}
              onClick={() => commit({ style: s.id, density: s.density, color: null }, `particles:${s.id}`)}
              className={cn('h-10 rounded-lg border text-sm transition-colors', spec.style === s.id ? 'border-accent bg-accent/10 text-accent-text' : 'border-border hover:bg-raised')}
            >
              {s.label}
            </button>
          ))}
        </div>
      </Section>

      <Section title="Cómo se ve">
        <SliderRow label="Cantidad" value={spec.density} min={0.02} max={1} step={0.02} format={pct} onLive={(v) => live({ density: v })} onCommit={(v) => commit({ density: v })} />
        <SliderRow label="Velocidad" value={spec.speed} min={0.2} max={3} step={0.1} format={(v) => `${seconds1(v)}×`} onLive={(v) => live({ speed: v })} onCommit={(v) => commit({ speed: v })} />
        <SliderRow label="Tamaño" value={spec.size} min={0.4} max={2.5} step={0.1} format={(v) => `${seconds1(v)}×`} onLive={(v) => live({ size: v })} onCommit={(v) => commit({ size: v })} />
        <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Color">
          {COLOURS.map((c) => (
            <button
              key={c.label}
              type="button"
              title={c.label}
              aria-label={c.label}
              aria-pressed={(spec.color ?? null) === c.value}
              onClick={() => commit({ color: c.value })}
              className={cn('size-7 rounded-full ring-1 ring-border transition-shadow', (spec.color ?? null) === c.value ? 'shadow-[0_0_0_2px_var(--accent)]' : '')}
              style={{ background: c.value ?? 'conic-gradient(#ff5a5a, #ffd24d, #5adf7a, #4db8ff, #b06cff, #ff5a5a)' }}
            />
          ))}
        </div>
        <Button variant="secondary" className="w-full" onClick={() => commit({ seed: spec.seed + 1 })}>
          <Dices /> Otra distribución
        </Button>
      </Section>

      <Section title="Cuándo se ve">
        {item.anchor === 'clip' ? <SliderRow label="Empieza tras" value={item.start} min={0} max={20} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ start: v })} /> : <SliderRow label="Empieza en" value={item.start} min={0} max={600} step={0.5} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ start: v })} />}
        <SliderRow label="Cuánto dura" value={item.duration} min={0.5} max={Math.max(30, Math.ceil(item.duration))} step={0.5} format={(v) => `${seconds1(v)} s`} onLive={(v) => onLive(item.id, { duration: v })} onCommit={(v) => edit({ duration: v })} />
        <Button variant="secondary" className="w-full" onClick={() => edit({ anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10) })}>
          Que se vea en toda la película
        </Button>
      </Section>

      <div className="space-y-2 border-t border-border pt-5">
        <Button variant="secondary" className="w-full" onClick={onClose}>
          <Check /> Listo
        </Button>
        <Button
          variant="danger"
          className="w-full"
          onClick={() => {
            session.edit((p) => removeOverlay(p, item.id), { kind: 'none' });
            onClose();
          }}
        >
          <Trash2 /> Quitar
        </Button>
      </div>
    </Shell>
  );
}
