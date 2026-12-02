import { Loader2, Palette } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { BeforeAfter, type RestorePair } from '@/components/inspector/RestorePanel';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';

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
}

/** "Colorear foto": off / on, strength, and a before / after check done by the server as the export would do it (restoration included). */
export function ColorizePanel({ on, amount, colorInfo, onOn, onAmount, preview }: ColorizePanelProps): React.JSX.Element {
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
      setError(e instanceof Error ? e.message.replace(/^Error invoking remote method '[^']+': (Error: )?/, '') : 'No se ha podido colorear la foto');
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-3" data-testid="colorize-panel">
      {!available ? <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground">Falta el modelo para colorear en este equipo.</p> : null}
      {available && colorInfo && !colorInfo.info.suggest && !on ? <p className="text-xs text-muted-foreground">Esta foto ya tiene color. Colorear sirve para fotos en blanco y negro o sepia.</p> : null}
      <Segmented<'off' | 'on'>
        label="Colorear foto"
        className="w-full [&>button]:flex-1 [&>button]:whitespace-nowrap [&>button]:px-1"
        value={on ? 'on' : 'off'}
        onChange={(v) => onOn(v === 'on')}
        options={[
          { value: 'off', label: 'No' },
          { value: 'on', label: 'Colorear' },
        ]}
      />
      {on ? (
        <>
          <p className="text-xs text-muted-foreground">Se aplica al final, después de restaurar. Se conserva el detalle de la foto original.</p>
          <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
            <span className="text-sm text-muted-foreground">Intensidad</span>
            <Slider aria-label="Intensidad del color" min={0.1} max={1} step={0.05} value={[live]} onValueChange={([v]) => v !== undefined && setLive(v)} onValueCommit={([v]) => v !== undefined && onAmount(v)} />
            <span className="text-right text-xs tabular">{Math.round(live * 100)}</span>
          </div>
          <Button variant="secondary" className="h-9 w-full" disabled={busy || !available} onClick={() => void run()} data-testid="colorize-preview">
            {busy ? <Loader2 className="animate-spin" /> : <Palette />} {pair ? 'Volver a comparar' : 'Ver antes y después'}
          </Button>
          {error ? <p className="text-xs text-destructive">{error}</p> : null}
          {pair ? (
            <div className="space-y-1.5" data-testid="colorize-compare">
              <BeforeAfter before={pair.before} after={pair.after} afterLabel="Coloreada" />
              <p className="text-xs text-muted-foreground">
                Resultado{pair.seconds > 0 ? ` en ${String(pair.seconds).replace('.', ',')} s` : ''}. También se ve en la vista previa.
              </p>
            </div>
          ) : null}
        </>
      ) : null}
    </div>
  );
}
