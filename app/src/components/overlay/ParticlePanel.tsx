import { Check, Dices, Trash2 } from 'lucide-react';
import { PARTICLE_STYLES, particleSpecOf, type OverlayItem, type ParticleSpec } from 'muninn-renderer';
import * as React from 'react';
import { Section, Shell } from '@/components/inspector/parts';
import { SliderRow } from '@/components/text/TextPanel';
import { Button } from '@/components/ui/button';
import { dataLabel } from '@/lib/dataLabels';
import { f, t, useT } from '@/lib/i18n';
import { overlayLabel, patchOverlay, removeOverlay } from '@/lib/overlay';
import type { Session } from '@/lib/session';
import { cn } from '@/lib/utils';

const pct = (v: number): string => f.percent(v);
const secs = (v: number): string => t('common.seconds_short', { value: f.number(v, 1) });
const times = (v: number): string => `${f.number(v, 1)}×`;

function colours(): { label: string; value: string | null }[] {
  return [
    { label: t('overlay.particles.colourDefault'), value: null },
  { label: t('overlay.particles.colourWhite'), value: '#ffffff' },
  { label: t('overlay.particles.colourGold'), value: '#ffcf5c' },
  { label: t('overlay.particles.colourPink'), value: '#ff8fb1' },
  { label: t('overlay.particles.colourBlue'), value: '#7cc4ff' },
  { label: t('overlay.particles.colourGreen'), value: '#8fe388' },
  { label: t('overlay.particles.colourRed'), value: '#ff4d5a' },
  ];
}

export interface ParticlePanelProps {
  session: Session;
  item: OverlayItem;
  filmSeconds: number;
  onClose: () => void;
  onLive: (id: string, change: Partial<OverlayItem>) => void;
}

/** Snow, rain, confetti and the rest over the whole frame: what, how many, how fast, how big and which colour. */
export function ParticlePanel({ session, item, filmSeconds, onClose, onLive }: ParticlePanelProps): React.JSX.Element {
  useT();
  const spec = particleSpecOf(item.source, item.particles);
  const edit = (change: Partial<OverlayItem>): void => session.edit((p) => patchOverlay(p, item.id, change), { kind: 'none' });
  const live = (change: Partial<ParticleSpec>): void => onLive(item.id, { particles: { ...spec, ...change } });
  const commit = (change: Partial<ParticleSpec>, source?: string): void => edit({ particles: { ...spec, ...change }, ...(source ? { source } : {}) });

  return (
    <Shell title={overlayLabel(item)} subtitle={(() => {
        const style = PARTICLE_STYLES.find((s) => s.id === spec.style);
        return style ? dataLabel('particle', style.id, style.label) : '';
      })()} onClose={onClose}>
      <p className="-mt-2 text-xs text-muted-foreground">{t('overlay.particles.intro')}</p>

      <Section title={t('overlay.particles.whatTitle')}>
        <div className="grid grid-cols-2 gap-1.5" role="group" aria-label={t('overlay.particles.typeLabel')}>
          {PARTICLE_STYLES.map((s) => (
            <button
              key={s.id}
              type="button"
              aria-pressed={spec.style === s.id}
              data-testid={`particles-${s.id}`}
              onClick={() => commit({ style: s.id, density: s.density, color: null }, `particles:${s.id}`)}
              className={cn('h-10 rounded-lg border text-sm transition-colors', spec.style === s.id ? 'border-accent bg-accent/10 text-accent-text' : 'border-border hover:bg-raised')}
            >
              {dataLabel('particle', s.id, s.label)}
            </button>
          ))}
        </div>
      </Section>

      <Section title={t('overlay.particles.lookTitle')}>
        <SliderRow label={t('common.amount')} value={spec.density} min={0.02} max={1} step={0.02} format={pct} onLive={(v) => live({ density: v })} onCommit={(v) => commit({ density: v })} />
        <SliderRow label={t('common.speed')} value={spec.speed} min={0.2} max={3} step={0.1} format={times} onLive={(v) => live({ speed: v })} onCommit={(v) => commit({ speed: v })} />
        <SliderRow label={t('common.size')} value={spec.size} min={0.4} max={2.5} step={0.1} format={times} onLive={(v) => live({ size: v })} onCommit={(v) => commit({ size: v })} />
        <div className="flex flex-wrap items-center gap-2" role="group" aria-label={t('overlay.particles.colour')}>
          {colours().map((c) => (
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
          <Dices /> {t('overlay.particles.reshuffle')}
        </Button>
      </Section>

      <Section title={t('overlay.when.title')}>
        {item.anchor === 'clip' ? <SliderRow label={t('overlay.when.startsAfter')} value={item.start} min={0} max={20} step={0.1} format={secs} onCommit={(v) => edit({ start: v })} /> : <SliderRow label={t('overlay.when.startsAt')} value={item.start} min={0} max={600} step={0.5} format={secs} onCommit={(v) => edit({ start: v })} />}
        <SliderRow label={t('overlay.when.length')} value={item.duration} min={0.5} max={Math.max(30, Math.ceil(item.duration))} step={0.5} format={secs} onLive={(v) => onLive(item.id, { duration: v })} onCommit={(v) => edit({ duration: v })} />
        <Button variant="secondary" className="w-full" onClick={() => edit({ anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10) })}>
          {t('overlay.when.wholeFilm')}
        </Button>
      </Section>

      <div className="space-y-2 border-t border-border pt-5">
        <Button variant="secondary" className="w-full" onClick={onClose}>
          <Check /> {t('overlay.panel.done')}
        </Button>
        <Button
          variant="danger"
          className="w-full"
          onClick={() => {
            session.edit((p) => removeOverlay(p, item.id), { kind: 'none' });
            onClose();
          }}
        >
          <Trash2 /> {t('common.remove')}
        </Button>
      </div>
    </Shell>
  );
}
