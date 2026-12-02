import { Loader2, ScanFace } from 'lucide-react';
import type { RestoreMode } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { fileUrl } from '@/lib/rpc';

export interface RestorePair {
  before: string;
  after: string;
  faces: number;
  seconds: number;
}

/** Two pictures of the same photo with a draggable divider: the left side shows the original, the right side the restored one. */
export function BeforeAfter({ before, after, afterLabel = 'Restaurada' }: { before: string; after: string; afterLabel?: string }): React.JSX.Element {
  const [split, setSplit] = useState(0.5);
  const box = useRef<HTMLDivElement>(null);
  const [aspect, setAspect] = useState(1.5);
  const place = (clientX: number): void => {
    const r = box.current?.getBoundingClientRect();
    if (r) {
      setSplit(Math.min(1, Math.max(0, (clientX - r.left) / r.width)));
    }
  };
  return (
    <div
      ref={box}
      role="slider"
      tabIndex={0}
      aria-label="Comparar antes y después"
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={Math.round(split * 100)}
      data-testid="restore-compare"
      className="relative w-full cursor-ew-resize touch-none select-none overflow-hidden rounded-xl bg-black ring-1 ring-border"
      style={{ aspectRatio: String(Math.max(0.5, Math.min(2.2, aspect))) }}
      onPointerDown={(e) => {
        e.currentTarget.setPointerCapture(e.pointerId);
        place(e.clientX);
      }}
      onPointerMove={(e) => e.buttons > 0 && place(e.clientX)}
      onKeyDown={(e) => {
        if (e.key === 'ArrowLeft') {
          setSplit((s) => Math.max(0, s - 0.05));
        }
        if (e.key === 'ArrowRight') {
          setSplit((s) => Math.min(1, s + 0.05));
        }
      }}
    >
      <img src={fileUrl(after)} alt={afterLabel} draggable={false} className="absolute inset-0 size-full object-contain" onLoad={(e) => setAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight))} />
      <img src={fileUrl(before)} alt="Original" draggable={false} className="absolute inset-0 size-full object-contain" style={{ clipPath: `inset(0 ${(1 - split) * 100}% 0 0)` }} />
      <span className="pointer-events-none absolute inset-y-0 w-0.5 bg-white shadow-[0_0_0_1px_rgba(0,0,0,0.35)]" style={{ left: `${split * 100}%` }} />
      <span className="pointer-events-none absolute top-2 rounded-full bg-black/65 px-2 py-0.5 text-[11px] text-white" style={{ left: 8 }}>
        Antes
      </span>
      <span className="pointer-events-none absolute right-2 top-2 rounded-full bg-black/65 px-2 py-0.5 text-[11px] text-white">Después</span>
    </div>
  );
}

export interface RestorePanelProps {
  mode: RestoreMode;
  amount: number;
  faceModel: boolean;
  /** Faces YuNet found in the photo (null: not known yet). */
  faces?: number | null;
  onMode: (mode: RestoreMode) => void;
  onAmount: (amount: number) => void;
  preview: (mode: RestoreMode, amount: number) => Promise<RestorePair>;
}

/** "Restaurar foto": off / faces / old photo, strength, and a before / after check done by the server as the export would do it. */
export function RestorePanel({ mode, amount, faceModel, onMode, onAmount, preview }: RestorePanelProps): React.JSX.Element {
  const [pair, setPair] = useState<RestorePair | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [live, setLive] = useState(amount);
  useEffect(() => setLive(amount), [amount]);
  useEffect(() => {
    setPair(null);
    setError(null);
  }, [mode]);
  const run = async (): Promise<void> => {
    setBusy(true);
    setError(null);
    try {
      setPair(await preview(mode === 'off' ? 'faces' : mode, amount));
    } catch (e) {
      setError(e instanceof Error ? e.message.replace(/^Error invoking remote method '[^']+': (Error: )?/, '') : 'No se ha podido restaurar la foto');
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-3" data-testid="restore-panel">
      {!faceModel ? <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground">Falta el modelo de restauración de caras en este equipo.</p> : null}
      <Segmented<RestoreMode>
        label="Restaurar foto"
        className="w-full [&>button]:flex-1 [&>button]:whitespace-nowrap [&>button]:px-1"
        value={mode}
        onChange={onMode}
        options={[
          { value: 'off', label: 'No' },
          { value: 'faces', label: 'Caras' },
          { value: 'old', label: 'Foto antigua' },
        ]}
      />
      {mode === 'faces' ? <p className="text-xs text-muted-foreground">Aclara las caras borrosas o con poca definición. No toca el resto de la foto.</p> : null}
      {mode === 'old' ? <p className="text-xs text-muted-foreground">Quita polvo y rayas, amplía la foto con IA y restaura las caras.</p> : null}
      {mode !== 'off' && pair && pair.faces === 0 ? <p className="text-xs text-muted-foreground">No se ven caras en esta foto: solo se aplica la limpieza.</p> : null}
      {mode !== 'off' ? (
        <>
          <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
            <span className="text-sm text-muted-foreground">Intensidad</span>
            <Slider aria-label="Intensidad de la restauración" min={0} max={1} step={0.05} value={[live]} onValueChange={([v]) => v !== undefined && setLive(v)} onValueCommit={([v]) => v !== undefined && onAmount(v)} />
            <span className="text-right text-xs tabular">{Math.round(live * 100)}</span>
          </div>
          <Button variant="secondary" className="h-9 w-full" disabled={busy || !faceModel} onClick={() => void run()} data-testid="restore-preview">
            {busy ? <Loader2 className="animate-spin" /> : <ScanFace />} {pair ? 'Volver a comparar' : 'Ver antes y después'}
          </Button>
          {error ? <p className="text-xs text-destructive">{error}</p> : null}
          {pair ? (
            <div className="space-y-1.5">
              <BeforeAfter before={pair.before} after={pair.after} />
              <p className="text-xs text-muted-foreground">
                {pair.faces === 1 ? '1 cara restaurada' : `${pair.faces} caras restauradas`}
                {pair.seconds > 0 ? ` en ${String(pair.seconds).replace('.', ',')} s` : ''}. Se aplica al exportar.
              </p>
            </div>
          ) : null}
        </>
      ) : null}
    </div>
  );
}
