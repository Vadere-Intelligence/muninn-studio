import * as React from 'react';
import { dataLabel } from '@/lib/dataLabels';
import { tDynamic, useT } from '@/lib/i18n';
import { vehicleColors, vehicleFor, VEHICLE_COLORS, VEHICLES } from 'muninn-renderer';
import { cn } from '@/lib/utils';

/** Colour a vehicle has in the picker when the map style's own is used. */
export const DEFAULT_VEHICLE_COLOR = '#e2452d';

/** A vehicle of the map as a small inline picture: the same shapes the film draws. */
export function VehicleIcon({ id, color, className }: { id: string; color?: string | null; className?: string }): React.JSX.Element {
  const def = vehicleFor(id);
  const colors = vehicleColors(color, DEFAULT_VEHICLE_COLOR, '#ffffff');
  return (
    <svg viewBox="-1.15 -0.95 2.3 1.9" aria-hidden="true" className={cn('h-8 w-auto', className)}>
      {def.parts.map((p, i) =>
        p.stroke ? <path key={i} d={p.d} fill="none" stroke={colors[p.role]} strokeWidth={p.stroke} strokeLinecap="round" strokeLinejoin="round" /> : <path key={i} d={p.d} fill={colors[p.role]} />,
      )}
    </svg>
  );
}

/** Tiles to pick a vehicle. `none` adds a first tile that hands the leg back to the film's vehicle. */
export function VehicleTiles({ value, color, onPick, columns = 4, none }: { value: string | null; color?: string | null; onPick: (id: string | null) => void; columns?: 3 | 4; none?: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <div role="radiogroup" aria-label={t('music.map.vehicleGroup')} className={cn('grid gap-1.5', columns === 3 ? 'grid-cols-3' : 'grid-cols-4')}>
      {none ? (
        <button
          type="button"
          role="radio"
          aria-checked={value === null}
          onClick={() => onPick(null)}
          className={cn('flex h-[68px] flex-col items-center justify-center gap-1 rounded-lg border px-1 text-center text-[11px] leading-tight transition-colors', value === null ? 'border-accent bg-accent/10 text-foreground' : 'border-border text-muted-foreground hover:bg-raised hover:text-foreground')}
        >
          {none}
        </button>
      ) : null}
      {VEHICLES.map((v) => (
        <button
          key={v.id}
          type="button"
          role="radio"
          aria-checked={value === v.id}
          aria-label={dataLabel('vehicle', v.id, v.label)}
          title={dataLabel('vehicle', v.id, v.label)}
          onClick={() => onPick(v.id)}
          className={cn('flex h-[68px] flex-col items-center justify-center gap-1.5 rounded-lg border px-1 transition-colors', value === v.id ? 'border-accent bg-accent/10 text-foreground' : 'border-border text-muted-foreground hover:bg-raised hover:text-foreground')}
        >
          <VehicleIcon id={v.id} color={color} className="h-7" />
          <span className="max-w-full truncate text-[10.5px] leading-none">{dataLabel('vehicle', v.id, v.label)}</span>
        </button>
      ))}
    </div>
  );
}

/** Palette and a free colour for the vehicle. `null` is the map style's own colour. */
export function VehicleColorPicker({ value, onChange }: { value: string | null; onChange: (hex: string | null) => void }): React.JSX.Element {
  const { t } = useT();
  const custom = value !== null && !VEHICLE_COLORS.some((c) => c.hex.toLowerCase() === value.toLowerCase());
  return (
    <div className="flex flex-wrap items-center gap-1.5" role="radiogroup" aria-label={t('music.map.colourGroup')}>
      <button
        type="button"
        role="radio"
        aria-checked={value === null}
        aria-label={t('music.map.styleColour')}
        title={t('music.map.styleColourTitle')}
        onClick={() => onChange(null)}
        className={cn('grid size-8 place-items-center rounded-full border text-[10px] font-semibold text-muted-foreground transition-shadow', value === null ? 'border-accent shadow-[0_0_0_2px_var(--accent)]' : 'border-border hover:text-foreground')}
      >
        {t('music.map.auto')}
      </button>
      {VEHICLE_COLORS.map((c) => (
        <button
          key={c.id}
          type="button"
          role="radio"
          aria-checked={value?.toLowerCase() === c.hex.toLowerCase()}
          aria-label={tDynamic(`music.map.color.${c.id}`, c.label)}
          title={tDynamic(`music.map.color.${c.id}`, c.label)}
          onClick={() => onChange(c.hex)}
          className={cn('size-8 rounded-full border border-black/15 transition-shadow dark:border-white/20', value?.toLowerCase() === c.hex.toLowerCase() && 'shadow-[0_0_0_2px_var(--surface),0_0_0_4px_var(--accent)]')}
          style={{ background: c.hex }}
        />
      ))}
      <label
        title={t('music.map.otherColour')}
        className={cn('relative grid size-8 cursor-pointer place-items-center overflow-hidden rounded-full border border-black/15 text-[15px] leading-none transition-shadow dark:border-white/20', custom && 'shadow-[0_0_0_2px_var(--surface),0_0_0_4px_var(--accent)]')}
        style={{ background: custom ? (value as string) : 'conic-gradient(#e2452d, #f4c430, #2f9e5b, #1f9fae, #2b6fd6, #7c4ddb, #e0559a, #e2452d)' }}
      >
        <input type="color" aria-label={t('music.map.otherColour')} value={custom ? (value as string) : '#2b6fd6'} onChange={(e) => onChange(e.target.value)} className="absolute inset-0 size-full cursor-pointer opacity-0" />
      </label>
    </div>
  );
}
