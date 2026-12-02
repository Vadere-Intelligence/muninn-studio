import { Snowflake, Waves } from 'lucide-react';
import * as React from 'react';
import { Section, SecondsLock } from '@/components/inspector/parts';
import { Switch } from '@/components/ui/switch';
import { cn } from '@/lib/utils';
import type { Clip } from '@/lib/types';

export const SPEEDS = [0.25, 0.5, 1, 2, 4] as const;

export function speedLabel(speed: number): string {
  return `${String(speed).replace('.', ',')}×`;
}

/** Speed of a video scene (slow motion, fast forward) and "freeze the picture". */
export function SpeedSection({
  clip,
  visible,
  onChange,
  onLength,
}: {
  clip: Clip;
  visible: number;
  onChange: (change: Partial<Pick<Clip, 'speed' | 'freeze' | 'stabilize'>>) => void;
  onLength: (seconds: number | null) => void;
}): React.JSX.Element {
  const speed = clip.speed ?? 1;
  const frozen = !!clip.freeze;
  return (
    <Section title="Velocidad" hint={frozen ? 'Se queda con la imagen del principio del recorte.' : speed === 1 ? 'Cámara lenta o rápida.' : speed < 1 ? 'Cámara lenta: el sonido también se alarga.' : 'Más rápido: el sonido también se acelera.'}>
      <div role="group" aria-label="Velocidad del vídeo" className={cn('flex h-10 items-center gap-1 rounded-lg bg-raised p-1', frozen && 'opacity-50')}>
        {SPEEDS.map((s) => (
          <button
            key={s}
            type="button"
            disabled={frozen}
            aria-pressed={speed === s}
            onClick={() => onChange({ speed: s })}
            className={cn('h-8 flex-1 rounded-md text-sm font-medium tabular transition-colors', speed === s ? 'bg-surface text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground')}
          >
            {speedLabel(s)}
          </button>
        ))}
      </div>
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="flex items-center gap-2 text-sm font-medium">
          <Snowflake className={cn('size-4', frozen ? 'text-accent-text' : 'text-muted-foreground')} />
          Congelar la imagen
        </span>
        <Switch checked={frozen} onCheckedChange={(on) => onChange({ freeze: on })} aria-label="Congelar la imagen" />
      </label>
      {frozen ? null : (
        <label className="flex min-h-10 items-center justify-between gap-4">
          <span className="flex items-center gap-2 text-sm font-medium">
            <Waves className={cn('size-4', clip.stabilize ? 'text-accent-text' : 'text-muted-foreground')} />
            <span>
              Estabilizar la imagen
              <span className="block text-xs font-normal text-muted-foreground">Quita las sacudidas. La primera vez tarda un poco.</span>
            </span>
          </span>
          <Switch checked={!!clip.stabilize} onCheckedChange={(on) => onChange({ stabilize: on })} aria-label="Estabilizar la imagen" />
        </label>
      )}
      {frozen ? <SecondsLock label="Duración" value={visible} locked={!!clip.durationLocked} min={1} max={15} step={0.5} onCommit={(s) => onLength(s)} onUnlock={() => onLength(null)} /> : null}
    </Section>
  );
}
