import { Palette } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { BeforeAfter, PairWait, type RestorePair } from '@/components/inspector/RestorePanel';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { useT } from '@/lib/i18n';
import { ModelOffer } from '@/components/ModelOffer';

/** What the server found out about the colour of a photo (`look.colorInfo`). */
export interface ColorInfo {
  available: boolean;
  info: { kind: 'color' | 'gray' | 'tinted'; suggest: boolean; meanChroma: number };
}

export interface ColorizePanelProps {
  on: boolean;
  amount: number;
  colorInfo: ColorInfo | null;
  onOn: (on: boolean) => void;
  onAmount: (amount: number) => void;
  preview: (amount: number) => Promise<RestorePair>;
  /** Width over height of the photo. */
  aspect?: number;
}

/** "Colorear foto": off / on, strength, and a before / after check done by the server as the export would do it (restoration included). */
export function ColorizePanel({ on, amount, colorInfo, onOn, onAmount, preview, aspect }: ColorizePanelProps): React.JSX.Element {
  const { t, f } = useT();
  const [pair, setPair] = useState<RestorePair | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [live, setLive] = useState(amount);
  useEffect(() => setLive(amount), [amount]);
  useEffect(() => {
    setPair(null);
    setError(null);
  }, [on, amount]);
  const available = colorInfo?.available ?? true;
  const run = async (): Promise<void> => {
    setBusy(true);
    setError(null);
    try {
      setPair(await preview(amount));
    } catch (e) {
      setError(e instanceof Error ? e.message.replace(/^Error invoking remote method '[^']+': (Error: )?/, '') : t('tools.colorize.failed'));
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-3" data-testid="colorize-panel">
      {!available ? <ModelOffer pack="colorize" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
      {available && colorInfo && !colorInfo.info.suggest && !on ? <p className="text-xs text-muted-foreground">{t('tools.colorize.alreadyColour')}</p> : null}
      <Segmented<'off' | 'on'>
        label={t('tools.colorize.label')}
        className="w-full [&>button]:flex-1 [&>button]:whitespace-nowrap [&>button]:px-1"
        value={on ? 'on' : 'off'}
        onChange={(v) => onOn(v === 'on')}
        options={[
          { value: 'off', label: t('tools.colorize.off') },
          { value: 'on', label: t('tools.colorize.on') },
        ]}
      />
      {on ? (
        <>
          <p className="text-xs text-muted-foreground">{t('tools.colorize.appliedLast')}</p>
          <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
            <span className="text-sm text-muted-foreground">{t('tools.colorize.strength')}</span>
            <Slider aria-label={t('tools.colorize.strengthLabel')} min={0.1} max={1} step={0.05} value={[live]} onValueChange={([v]) => v !== undefined && setLive(v)} onValueCommit={([v]) => v !== undefined && onAmount(v)} />
            <span className="text-right text-xs tabular">{Math.round(live * 100)}</span>
          </div>
          <Button variant="secondary" className="h-9 w-full" disabled={busy || !available} onClick={() => void run()} data-testid="colorize-preview">
            {busy ? <Spinner /> : <Palette />} {pair ? t('tools.colorize.compareAgain') : t('tools.colorize.compare')}
          </Button>
          {error ? <p className="text-xs text-destructive">{error}</p> : null}
          {busy && !pair ? <PairWait aspect={aspect} text={t('inspector.look.workingOnPhoto')} /> : null}
          {pair ? (
            <div className="space-y-1.5" data-testid="colorize-compare">
              <BeforeAfter before={pair.before} after={pair.after} afterLabel={t('tools.colorize.after')} aspect={aspect} />
              <p className="text-xs text-muted-foreground">
                {t('tools.colorize.result', { time: pair.seconds > 0 ? t('tools.colorize.resultTime', { seconds: f.number(pair.seconds, 2) }) : '' })}
              </p>
            </div>
          ) : null}
        </>
      ) : null}
    </div>
  );
}
