import type { Look } from 'muninn-renderer';
import { Wand2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Slider } from '@/components/ui/slider';
import { friendlyError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { autoMessageKey, autoPatch, hasPerspective, PERSPECTIVE_SLIDERS, perspectivePatch, perspectiveText, type PerspectiveEstimate } from '@/lib/perspective';
import { rpc } from '@/lib/rpc';
import type { TKey } from '@/locales';
import { cn } from '@/lib/utils';

/**
 * «Perspectiva»: vertical and horizontal keystone, lens distortion and the «Automático» button, which looks for strong straight lines in the photo and levels the
 * converging verticals and a clear horizon. The sliders write `look.perspective`; the picture below (the crop editor) shows the corrected photo.
 */
export function PerspectivePanel({ source, look, onLive, onCommit }: { source?: string; look: Look | null; onLive: (patch: Partial<Look>) => void; onCommit: (patch: Partial<Look>) => void }): React.JSX.Element {
  const { t } = useT();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<TKey | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  // A new photo or a change of the look elsewhere makes the last answer stale.
  useEffect(() => {
    setMessage(null);
    setProblem(null);
  }, [source]);

  const detect = async (): Promise<void> => {
    if (!source || busy) {
      return;
    }
    setBusy(true);
    setMessage(null);
    setProblem(null);
    try {
      const est = await rpc<PerspectiveEstimate>('perspective.detect', { source, rotate: (((look?.rotate ?? 0) % 360) + 360) % 360 }).promise;
      const patch = autoPatch(look, est);
      if (patch) {
        onCommit(patch);
      }
      setMessage(autoMessageKey(est));
    } catch (e) {
      setProblem(t('inspector.perspective.failed', { message: friendlyError(e) }));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-2.5 border-t border-border pt-3" data-testid="perspective-panel">
      <div>
        <p className="text-sm font-medium leading-tight">{t('inspector.perspective.title')}</p>
        <p className="text-xs text-muted-foreground">{t('inspector.perspective.hint')}</p>
      </div>
      {PERSPECTIVE_SLIDERS.map((def) => {
        const value = look?.perspective?.[def.key] ?? 0;
        const label = def.label;
        return (
          <div key={def.key} className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
            <button type="button" className="truncate text-left text-sm text-muted-foreground hover:text-foreground" onDoubleClick={() => onCommit({ perspective: perspectivePatch(look?.perspective, { [def.key]: 0 }) })} title={t('inspector.develop.resetHint')}>
              {label}
            </button>
            <Slider
              aria-label={label}
              data-testid={`perspective-${def.key}`}
              min={def.min}
              max={def.max}
              step={def.step}
              value={[value]}
              onValueChange={([v]) => v !== undefined && onLive({ perspective: perspectivePatch(look?.perspective, { [def.key]: v }) })}
              onValueCommit={([v]) => v !== undefined && onCommit({ perspective: perspectivePatch(look?.perspective, { [def.key]: v }) })}
            />
            <span className={cn('text-right text-xs tabular', value === 0 ? 'text-muted-foreground' : 'text-foreground')}>{perspectiveText(value)}</span>
          </div>
        );
      })}
      <div className="flex flex-wrap items-center gap-2">
        <Button variant="secondary" className="h-9" disabled={!source || busy} onClick={() => void detect()} data-testid="perspective-auto">
          {busy ? <Spinner /> : <Wand2 />} {t('inspector.perspective.auto')}
        </Button>
        {hasPerspective(look?.perspective) ? (
          <Button variant="ghost" className="h-9" onClick={() => onCommit({ perspective: null })} data-testid="perspective-reset">
            {t('inspector.perspective.reset')}
          </Button>
        ) : null}
      </div>
      {message ? (
        <p className="text-xs text-muted-foreground" data-testid="perspective-message">
          {t(message)}
        </p>
      ) : null}
      {problem ? <p className="text-xs text-destructive">{problem}</p> : null}
    </div>
  );
}
