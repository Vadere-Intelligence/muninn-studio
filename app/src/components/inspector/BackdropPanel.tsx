import type { BackgroundBlur, LocalMask } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Slider } from '@/components/ui/slider';
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { backdropPatch, backdropValues, enableBackdrop, subjectRasterFrom } from '@/lib/backdrop';
import { friendlyError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { rpc } from '@/lib/rpc';
import { ModelOffer } from '@/components/ModelOffer';
import { useModelsRevision } from '@/lib/modelFeatures';

interface SelectReply {
  width: number;
  height: number;
  data: string;
  coverage: number;
}

function Row({ label, shown, children }: { label: string; shown: string; children: React.ReactNode }): React.JSX.Element {
  return (
    <div className="grid grid-cols-[7.5rem_1fr_2.75rem] items-center gap-2">
      <span className="truncate text-sm text-muted-foreground">{label}</span>
      {children}
      <span className="text-right text-xs tabular">{shown}</span>
    </div>
  );
}

/**
 * «Desenfoque de fondo»: the portrait-mode blur. The switch takes the subject from a «Sujeto» or «Fondo» mask the photo already has, or asks the server to bake
 * it (the same ISNet selection the local masks use); the sliders are the amount, the softness of the edge and the bloom of the bright spots.
 */
export function BackdropPanel({ source, blur, masks, onLive, onCommit }: { source: string; blur: BackgroundBlur | null; masks: LocalMask[] | null; onLive: (blur: BackgroundBlur | null) => void; onCommit: (blur: BackgroundBlur | null) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [available, setAvailable] = useState<boolean | null>(null);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const [live, setLive] = useState<BackgroundBlur | null>(blur);
  useEffect(() => setLive(blur), [blur]);
  const models = useModelsRevision();
  useEffect(() => {
    let alive = true;
    void rpc<{ subject: boolean }>('masks.info', {}).promise.then((i) => alive && setAvailable(i.subject)).catch(() => alive && setAvailable(false));
    return () => {
      alive = false;
    };
  }, [models]);

  const on = blur?.enabled === true;
  const own = subjectRasterFrom(masks);
  const shown = live ?? blur;
  const { amount, softness, bloom } = backdropValues(shown);
  const pct = (v: number): string => f.percent(Math.round(v * 100) / 100, 0);
  const slide = (patch: Partial<BackgroundBlur>): void => {
    const next = backdropPatch(blur, patch);
    setLive(next);
    onLive(next);
  };

  const turnOn = async (): Promise<void> => {
    if (busy) {
      return;
    }
    setProblem(null);
    if (own) {
      onCommit(enableBackdrop(blur, own));
      return;
    }
    setBusy(true);
    try {
      const r = await rpc<SelectReply>('masks.select', { source, kind: 'subject' }).promise;
      if (r.coverage < 0.004) {
        setProblem(t('tools.backdrop.nothingFound'));
        return;
      }
      onCommit(enableBackdrop(blur, { width: r.width, height: r.height, data: r.data }));
    } catch (e) {
      setProblem(t('tools.backdrop.failed', { message: friendlyError(e) }));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-3" data-testid="backdrop-panel">
      <label className="flex items-center justify-between gap-3">
        <span className="min-w-0">
          <span className="block text-sm font-medium leading-tight">{t('tools.backdrop.switch')}</span>
          <span className="block text-xs text-muted-foreground">{t('tools.backdrop.hint')}</span>
        </span>
        {busy ? (
          <Spinner className="text-muted-foreground" />
        ) : (
          <Switch checked={on} disabled={available === false && !own} onCheckedChange={(next) => (next ? void turnOn() : onCommit(backdropPatch(blur, { enabled: false })))} aria-label={t('tools.backdrop.switch')} data-testid="backdrop-switch" />
        )}
      </label>
      {available === false && !own ? <ModelOffer pack="select" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
      {busy ? (
        <p role="status" className="text-xs text-muted-foreground">
          {t('tools.backdrop.working')}…
        </p>
      ) : null}
      {problem ? <p className="text-xs text-destructive">{problem}</p> : null}
      {on ? (
        <>
          <Row label={t('tools.backdrop.amount')} shown={pct(amount)}>
            <Slider aria-label={t('tools.backdrop.amount')} data-testid="backdrop-amount" min={0} max={1} step={0.02} value={[amount]} onValueChange={([v]) => v !== undefined && slide({ amount: v })} onValueCommit={([v]) => v !== undefined && onCommit(backdropPatch(blur, { amount: v }))} />
          </Row>
          <Row label={t('tools.backdrop.softness')} shown={pct(softness)}>
            <Slider aria-label={t('tools.backdrop.softness')} data-testid="backdrop-softness" min={0} max={1} step={0.02} value={[softness]} onValueChange={([v]) => v !== undefined && slide({ softness: v })} onValueCommit={([v]) => v !== undefined && onCommit(backdropPatch(blur, { softness: v }))} />
          </Row>
          <Row label={t('tools.backdrop.bloom')} shown={pct(bloom)}>
            <Slider aria-label={t('tools.backdrop.bloom')} data-testid="backdrop-bloom" min={0} max={1} step={0.02} value={[bloom]} onValueChange={([v]) => v !== undefined && slide({ bloom: v })} onValueCommit={([v]) => v !== undefined && onCommit(backdropPatch(blur, { bloom: v }))} />
          </Row>
        </>
      ) : null}
    </div>
  );
}
