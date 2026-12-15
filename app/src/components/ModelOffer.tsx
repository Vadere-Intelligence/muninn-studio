import { Download, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef } from 'react';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { bytesToDownload, useModels } from '@/lib/models';
import { useT } from '@/lib/i18n';

/**
 * «Para esto hace falta el extra «Cámara lenta» (22 MB).» with a button that downloads that extra right there, its progress and its end.
 * Shown where a feature needs an extra that is not installed, instead of sending the person to look for it in the settings.
 */
export function ModelOffer({ pack, note, onInstalled, className, testId }: { pack: string; /** What works meanwhile, said before the offer («Mientras tanto, márcalos con el pincel.»). */ note?: string; /** Called once the extra is on disk. */ onInstalled?: () => void; className?: string; testId?: string }): React.JSX.Element | null {
  const { t, f } = useT();
  const models = useModels();
  const view = models.views.find((v) => v.pack.id === pack);
  const installed = view?.status === 'installed';
  const told = useRef(false);
  useEffect(() => {
    if (installed && !told.current) {
      told.current = true;
      onInstalled?.();
    }
  }, [installed, onInstalled]);
  // until the folder has been looked at nothing is offered: an extra that is already there would flash as missing
  if (!view || installed || (!models.snapshot && !models.message)) {
    return null;
  }
  const name = t(`models.pack.${pack}.name` as 'models.pack.faces.name');
  const size = f.bytes(bytesToDownload([pack], models.views));
  const mine = models.active.includes(pack);
  const other = models.active.length > 0 && !mine;
  const p = models.progress;
  const fraction = mine && p && p.overallTotal > 0 ? p.overallDone / p.overallTotal : 0;
  return (
    <div className={className ?? 'space-y-2 rounded-lg border border-border p-3'} data-testid={testId ?? `model-offer-${pack}`}>
      <p className="text-sm">
        {note ? <span className="text-muted-foreground">{note} </span> : null}
        {t('models.offer.needs', { name, size })}
      </p>
      {mine ? (
        <div className="space-y-1.5">
          <Progress value={fraction} label={t('models.progress')} />
          <div className="flex items-center justify-between gap-3">
            <p className="text-xs text-muted-foreground tabular" aria-live="polite">
              {p ? t('models.offer.downloading', { percent: f.percent(fraction) }) : t('models.state.queued')}
            </p>
            <Button variant="ghost" className="h-8 px-2 text-xs" disabled={models.cancelling} onClick={models.cancel}>
              <X /> {models.cancelling ? t('models.cancelling') : t('models.cancel')}
            </Button>
          </div>
        </div>
      ) : (
        <div className="flex flex-wrap items-center gap-3">
          <Button variant="outline" className="bg-surface" disabled={other} onClick={() => void models.start([pack])}>
            <Download /> {view.status === 'partial' ? t('models.offer.resume') : t('models.offer.download')}
          </Button>
          {other ? <span className="text-xs text-muted-foreground">{t('models.offer.waitOther')}</span> : null}
        </div>
      )}
      {models.message?.failed ? (
        <p className="text-xs text-destructive" role="alert">
          {models.message.text}
        </p>
      ) : null}
    </div>
  );
}
