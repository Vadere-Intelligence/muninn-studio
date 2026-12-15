import { ScanFace } from 'lucide-react';
import type { RestoreMode } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { PictureWait } from '@/components/inspector/PictureWait';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { useT } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { ModelOffer } from '@/components/ModelOffer';
import { SplitKnob } from '@/components/photo/SplitHandle';

export interface RestorePair {
  before: string;
  after: string;
  faces: number;
  seconds: number;
}

const pairShape = (aspect: number): string => String(Math.max(0.5, Math.min(2.2, aspect)));

/** The place of the before / after while the server makes it. */
export function PairWait({ aspect = 1.5, text }: { aspect?: number; text: string }): React.JSX.Element {
  return (
    <div className="relative w-full overflow-hidden rounded-xl" style={{ aspectRatio: pairShape(aspect) }}>
      <PictureWait text={text} />
    </div>
  );
}

/** Two pictures of the same photo with a draggable divider: the left side shows the original, the right side the restored one. */
export function BeforeAfter({ before, after, afterLabel, aspect: known = 1.5, beforeLayer, afterLayer }: { before: string; after: string; afterLabel?: string; /** What goes over each picture (its sharp pixels, when it is looked at closely); cut by the divider too. */ beforeLayer?: React.ReactNode; afterLayer?: React.ReactNode; /** Width over height, when it is known before the pictures load. */ aspect?: number }): React.JSX.Element {
  const { t } = useT();
  const [split, setSplit] = useState(0.5);
  const box = useRef<HTMLDivElement>(null);
  const [aspect, setAspect] = useState(known);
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
      aria-label={t('tools.restore.compare')}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={Math.round(split * 100)}
      data-testid="restore-compare"
      className="group/split relative w-full cursor-ew-resize touch-none select-none overflow-hidden rounded-xl bg-black ring-1 ring-border"
      style={{ aspectRatio: pairShape(aspect) }}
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
      <img src={fileUrl(after)} alt={afterLabel ?? t('tools.restore.afterDefault')} draggable={false} className="absolute inset-0 size-full object-contain" onLoad={(e) => setAspect(e.currentTarget.naturalWidth / Math.max(1, e.currentTarget.naturalHeight))} />
      {afterLayer ? <div className="pointer-events-none absolute inset-0">{afterLayer}</div> : null}
      <img src={fileUrl(before)} alt={t('tools.restore.original')} draggable={false} className="absolute inset-0 size-full object-contain" style={{ clipPath: `inset(0 ${(1 - split) * 100}% 0 0)` }} />
      {beforeLayer ? <div className="pointer-events-none absolute inset-0" style={{ clipPath: `inset(0 ${(1 - split) * 100}% 0 0)` }}>{beforeLayer}</div> : null}
      <SplitKnob at={split} />
      <span className="pointer-events-none absolute top-2 rounded-full bg-black/65 px-2 py-0.5 text-[11px] text-white" style={{ left: 8 }}>
        {t('tools.restore.before')}
      </span>
      <span className="pointer-events-none absolute right-2 top-2 rounded-full bg-black/65 px-2 py-0.5 text-[11px] text-white">{t('tools.restore.after')}</span>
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
  /** Width over height of the photo. */
  aspect?: number;
}

/** "Restaurar foto": off / faces / old photo, strength, and a before / after check done by the server as the export would do it. */
export function RestorePanel({ mode, amount, faceModel, onMode, onAmount, preview, aspect }: RestorePanelProps): React.JSX.Element {
  const { t, f } = useT();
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
      setError(e instanceof Error ? e.message.replace(/^Error invoking remote method '[^']+': (Error: )?/, '') : t('tools.restore.failed'));
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-3" data-testid="restore-panel">
      {!faceModel ? <ModelOffer pack="restore" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
      <Segmented<RestoreMode>
        label={t('tools.restore.label')}
        className="w-full [&>button]:flex-1 [&>button]:whitespace-nowrap [&>button]:px-1"
        value={mode}
        onChange={onMode}
        options={[
          { value: 'off', label: t('tools.restore.off') },
          { value: 'faces', label: t('tools.restore.faces') },
          { value: 'old', label: t('tools.restore.old') },
        ]}
      />
      {mode === 'faces' ? <p className="text-xs text-muted-foreground">{t('tools.restore.facesHint')}</p> : null}
      {mode === 'old' ? <p className="text-xs text-muted-foreground">{t('tools.restore.oldHint')}</p> : null}
      {mode !== 'off' && pair && pair.faces === 0 ? <p className="text-xs text-muted-foreground">{t('tools.restore.noFaces')}</p> : null}
      {mode !== 'off' ? (
        <>
          <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
            <span className="text-sm text-muted-foreground">{t('tools.restore.strength')}</span>
            <Slider aria-label={t('tools.restore.strengthLabel')} min={0} max={1} step={0.05} value={[live]} onValueChange={([v]) => v !== undefined && setLive(v)} onValueCommit={([v]) => v !== undefined && onAmount(v)} />
            <span className="text-right text-xs tabular">{Math.round(live * 100)}</span>
          </div>
          <Button variant="secondary" className="h-9 w-full" disabled={busy || !faceModel} onClick={() => void run()} data-testid="restore-preview">
            {busy ? <Spinner /> : <ScanFace />} {pair ? t('tools.restore.compareAgain') : t('tools.restore.compareBtn')}
          </Button>
          {error ? <p className="text-xs text-destructive">{error}</p> : null}
          {busy && !pair ? <PairWait aspect={aspect} text={t('inspector.look.workingOnPhoto')} /> : null}
          {pair ? (
            <div className="space-y-1.5">
              <BeforeAfter before={pair.before} after={pair.after} aspect={aspect} />
              <p className="text-xs text-muted-foreground">
                {t('tools.restore.summary', { faces: t('tools.restore.restoredFaces', { count: pair.faces }), time: pair.seconds > 0 ? t('tools.restore.summaryTime', { seconds: f.number(pair.seconds, 2) }) : '' })}
              </p>
            </div>
          ) : null}
        </>
      ) : null}
    </div>
  );
}
