import { Sparkles } from 'lucide-react';
import * as React from 'react';
import { dataLabel } from '@/lib/dataLabels';
import { useT } from '@/lib/i18n';
import { onColor, type ThemeInfo } from '@/lib/themes';
import { cn } from '@/lib/utils';

/** Animated thumbnail of a theme: a slow drifting picture in its colours with the theme's own title font. */
export function ThemeThumb({ theme, label, className }: { theme: ThemeInfo; label?: string; className?: string }): React.JSX.Element {
  const [a, b, accent] = theme.swatch;
  const ink = onColor(a);
  return (
    <span aria-hidden="true" className={cn('relative block aspect-video w-full overflow-hidden rounded-lg', className)} style={{ background: `linear-gradient(135deg, ${a}, ${b})`, containerType: 'inline-size' }}>
      <span className="theme-drift absolute inset-[-12%]" style={{ background: `radial-gradient(70% 90% at 25% 30%, ${b}, transparent 70%), radial-gradient(60% 80% at 80% 80%, ${a}, transparent 65%)` }} />
      <span className="theme-glow absolute -right-1/4 -top-1/3 size-[75%] rounded-full blur-xl" style={{ background: `radial-gradient(circle, ${accent}, transparent 68%)` }} />
      <span className="absolute inset-0 flex flex-col items-center justify-center gap-1 px-2 text-center" style={{ color: ink }}>
        <span
          className="max-w-full truncate leading-tight"
          style={{ fontSize: 'clamp(10px, 14cqw, 20px)', fontFamily: `"${theme.font}", "Plus Jakarta Sans", sans-serif`, fontWeight: 600, textShadow: ink === '#ffffff' ? '0 1px 8px rgba(0,0,0,0.45)' : '0 1px 6px rgba(255,255,255,0.35)' }}
        >
          {label ?? dataLabel('theme', theme.id, theme.name)}
        </span>
        <span className="h-0.5 w-6 rounded-full" style={{ background: accent }} />
      </span>
    </span>
  );
}

/**
 * "Elige un estilo": one tile per theme (animated thumbnail) plus "Automático", which keeps Muninn's own choices.
 * The row is optional: nothing has to be picked to make a film.
 */
export function ThemePicker({ themes, value, onChange, compact = false }: { themes: ThemeInfo[]; value: string | null; onChange: (id: string | null) => void; compact?: boolean }): React.JSX.Element {
  const { t } = useT();
  return (
    <div role="radiogroup" aria-label={t('misc.themePicker.label')} className={cn('grid gap-2', compact ? 'grid-cols-3' : 'grid-cols-9')}>
      <Tile selected={value === null} name={t('common.auto')} onClick={() => onChange(null)} title={t('misc.themePicker.autoHint')}>
        <span className="relative flex aspect-video w-full flex-col items-center justify-center gap-1 overflow-hidden rounded-lg bg-raised text-muted-foreground" style={{ containerType: 'inline-size' }}>
          <Sparkles className="size-4" aria-hidden="true" />
          <span className="max-w-full truncate px-2 font-semibold leading-tight text-foreground" style={{ fontSize: 'clamp(10px, 14cqw, 20px)' }}>
            {t('common.auto')}
          </span>
        </span>
      </Tile>
      {themes.map((th) => (
        <Tile key={th.id} selected={value === th.id} name={dataLabel('theme', th.id, th.name)} onClick={() => onChange(th.id)} title={dataLabel('themeBlurb', th.id, th.blurb)}>
          <ThemeThumb theme={th} />
        </Tile>
      ))}
    </div>
  );
}

/** One pattern for «selected» in every tile: a 2 px accent border and a soft accent background. The name is the one written inside the picture. */
function Tile({ selected, name, title, onClick, children }: { selected: boolean; name: string; title: string; onClick: () => void; children: React.ReactNode }): React.JSX.Element {
  return (
    <button
      type="button"
      role="radio"
      aria-checked={selected}
      aria-label={name}
      title={title}
      onClick={onClick}
      className={cn(
        'group block min-w-0 rounded-xl border-2 p-1.5 text-left outline-none transition-colors focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-background',
        selected ? 'border-accent bg-accent/10' : 'border-transparent hover:bg-raised',
      )}
    >
      {children}
    </button>
  );
}
