import { CheckCircle2, FileAudio, FileVideo, FolderOpen, Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { PanelShell, remainingText } from '@/components/ExportShell';
import { timeText, type EstimateInput } from '@/lib/estimate';
import { friendlyError } from '@/lib/errors';
import { baseName, clock } from '@/lib/format';
import { useJobs, useKeepAwake } from '@/lib/jobs';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent } from '@/lib/types';
import { markBusy } from '@/lib/busy';
import { PowerOption } from '@/components/PowerOption';

type Stabilize = 'off' | 'soft' | 'normal' | 'strong';
type ImageNoise = 'off' | 'light' | 'strong';

export interface CleanChoice {
  audioNoise: boolean;
  normalize: boolean;
  stabilize: Stabilize;
  imageNoise: ImageNoise;
}

export const DEFAULT_CLEAN: CleanChoice = { audioNoise: true, normalize: false, stabilize: 'off', imageNoise: 'off' };

/** The `options` of `media.clean`. */
export function cleanOptions(c: CleanChoice, video: boolean): Record<string, unknown> {
  return { audioNoise: c.audioNoise, normalize: c.normalize, ...(video ? { stabilize: c.stabilize, imageNoise: c.imageNoise } : {}) };
}

/** Is anything chosen that the file can use? */
export function hasWork(c: CleanChoice, video: boolean): boolean {
  return c.audioNoise || c.normalize || (video && (c.stabilize !== 'off' || c.imageNoise !== 'off'));
}

export function cleanEstimateInput(c: CleanChoice, video: boolean, seconds: number): EstimateInput {
  return { kind: 'clean', quantity: seconds, clean: { video, audioNoise: c.audioNoise, normalize: c.normalize, stabilize: video && c.stabilize !== 'off', imageNoise: video && c.imageNoise !== 'off' } };
}

type Phase = { name: 'config' } | { name: 'running'; fraction: number; stage: string; started: number } | { name: 'done'; path: string; seconds: number } | { name: 'error'; message: string };

interface Picked {
  path: string;
  video: boolean;
  seconds: number;
}

function Row({ title, hint, children }: { title: string; hint: string; children: React.ReactNode }): React.JSX.Element {
  return (
    <div className="flex min-h-10 items-center justify-between gap-4">
      <div className="min-w-0">
        <div className="text-sm font-medium">{title}</div>
        <div className="text-xs text-muted-foreground">{hint}</div>
      </div>
      {children}
    </div>
  );
}

function CleanBody({ onClose, initial }: { onClose: () => void; initial?: Picked }): React.JSX.Element {
  const jobs = useJobs();
  const [picked, setPicked] = useState<Picked | null>(initial ?? null);
  const [choice, setChoice] = useState<CleanChoice>(DEFAULT_CLEAN);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const call = useRef<{ cancel: () => void } | null>(null);
  const [, tick] = useState(0);
  const running = phase.name === 'running';
  useKeepAwake('clean', running);
  useEffect(() => {
    markBusy('clean', running ? 'Se está limpiando un archivo' : null);
    if (!running) {
      return;
    }
    const timer = window.setInterval(() => tick((n) => n + 1), 1000);
    return () => {
      window.clearInterval(timer);
      markBusy('clean', null);
    };
  }, [running]);
  useEffect(() => () => call.current?.cancel(), []);

  const set = <K extends keyof CleanChoice>(key: K, value: CleanChoice[K]): void => setChoice((c) => ({ ...c, [key]: value }));

  const pick = async (): Promise<void> => {
    const path = await window.muninn.pickMediaFile();
    if (!path) {
      return;
    }
    try {
      const info = await rpc<{ kind: 'photo' | 'video' | 'audio'; duration: number }>('media.info', { path }).promise;
      if (info.kind === 'photo') {
        toast.error('Eso es una foto', { description: 'Elige un archivo de audio o de vídeo.' });
        return;
      }
      setPicked({ path, video: info.kind === 'video', seconds: info.duration });
    } catch (e) {
      toast.error('No se ha podido abrir ese archivo', { description: friendlyError(e) });
    }
  };

  const params = picked ? { path: picked.path, options: cleanOptions(choice, picked.video) } : null;
  const input = picked ? cleanEstimateInput(choice, picked.video, picked.seconds) : null;
  const ready = picked !== null && hasWork(choice, picked.video);

  const start = async (): Promise<void> => {
    if (!params || !picked) {
      return;
    }
    if (jobs.running) {
      toast('La cola está trabajando', { description: 'Añade la limpieza a la cola y se hará después.' });
      return;
    }
    const started = Date.now();
    setPhase({ name: 'running', fraction: 0, stage: 'cleaning', started });
    const handle = rpc<{ path: string }>('media.clean', params, (p: ProgressEvent) => setPhase({ name: 'running', fraction: p.total > 0 ? p.done / p.total : 0, stage: p.stage, started }));
    call.current = handle;
    try {
      const r = await handle.promise;
      const seconds = (Date.now() - started) / 1000;
      jobs.record(cleanEstimateInput(choice, picked.video, picked.seconds), seconds);
      setPhase({ name: 'done', path: r.path, seconds });
      jobs.afterDirect(true);
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'config' });
        toast('Limpieza cancelada');
      } else {
        setPhase({ name: 'error', message: friendlyError(e) });
      }
    }
  };

  const enqueue = (): void => {
    if (!params || !picked || !input) {
      return;
    }
    jobs.enqueue({ kind: 'clean', title: `Limpiar ${baseName(picked.path)}`, detail: picked.video ? 'Vídeo · se guarda junto al original' : 'Audio · se guarda junto al original', method: 'media.clean', params, allow: [picked.path], input });
    toast.success('Añadido a la cola', { action: { label: 'Ver la cola', onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  if (phase.name === 'running') {
    const left = remainingText((Date.now() - phase.started) / 1000, phase.fraction);
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            Cancelar
          </Button>
        }
      >
        <div className="space-y-5">
          <div>
            <p className="font-medium" aria-live="polite">
              {phase.stage === 'analysing' ? 'Mirando cómo se mueve la imagen…' : 'Limpiando el archivo…'}
            </p>
            <p className="text-sm text-muted-foreground tabular">{Math.round(phase.fraction * 100)} %</p>
          </div>
          <Progress value={phase.fraction} label="Progreso de la limpieza" />
          <p className="text-xs text-muted-foreground tabular">{left ?? 'Calculando el tiempo que queda…'}</p>
        </div>
      </PanelShell>
    );
  }

  if (phase.name === 'done') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="secondary" onClick={() => window.muninn.showInFolder(phase.path)}>
              <FolderOpen /> Mostrar en la carpeta
            </Button>
            <Button variant="primary" onClick={onClose}>
              Cerrar
            </Button>
          </>
        }
      >
        <div className="flex items-start gap-3" data-testid="clean-done">
          <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
          <div className="min-w-0 text-sm">
            <p className="font-medium">Archivo limpio</p>
            <p className="select-text break-all text-muted-foreground">{baseName(phase.path)}</p>
            <p className="text-muted-foreground">Ha tardado {clock(phase.seconds)}. El original sigue como estaba.</p>
          </div>
        </div>
      </PanelShell>
    );
  }

  if (phase.name === 'error') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={onClose}>
              Cerrar
            </Button>
            <Button variant="secondary" onClick={() => setPhase({ name: 'config' })}>
              Volver a intentarlo
            </Button>
          </>
        }
      >
        <p className="select-text text-sm text-destructive">No se ha podido limpiar. {phase.message}</p>
      </PanelShell>
    );
  }

  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            Cancelar
          </Button>
          <Button variant="secondary" disabled={!ready} onClick={enqueue}>
            Añadir a la cola
          </Button>
          <Button variant="primary" disabled={!ready} onClick={() => void start()}>
            Limpiar
          </Button>
        </>
      }
    >
      <div className="space-y-5">
        <button type="button" onClick={() => void pick()} className="flex w-full items-center gap-3 rounded-lg bg-raised px-3 py-3 text-left hover:bg-border" data-testid="clean-pick">
          {picked ? picked.video ? <FileVideo className="size-5 shrink-0 text-accent-text" /> : <FileAudio className="size-5 shrink-0 text-accent-text" /> : <Sparkles className="size-5 shrink-0 text-muted-foreground" />}
          <span className="min-w-0 flex-1">
            <span className="block truncate text-sm font-medium">{picked ? baseName(picked.path) : 'Elegir un audio o un vídeo…'}</span>
            <span className="block text-xs text-muted-foreground">{picked ? `${picked.video ? 'Vídeo' : 'Audio'} · ${clock(picked.seconds)} · pulsa para cambiarlo` : 'No hace falta tener una película hecha.'}</span>
          </span>
        </button>
        <div className="space-y-3">
          <Row title="Quitar el ruido del audio" hint="Siseo, ventilador, zumbido de fondo.">
            <Switch checked={choice.audioNoise} onCheckedChange={(v) => set('audioNoise', v)} aria-label="Quitar el ruido del audio" />
          </Row>
          <Row title="Normalizar el volumen" hint="Deja el sonido a un volumen parejo y cómodo.">
            <Switch checked={choice.normalize} onCheckedChange={(v) => set('normalize', v)} aria-label="Normalizar el volumen" />
          </Row>
          {picked?.video ? (
            <>
              <div className="space-y-1.5">
                <div className="text-sm font-medium">Estabilizar la imagen</div>
                <Segmented<Stabilize> label="Estabilizar la imagen" fill value={choice.stabilize} onChange={(v) => set('stabilize', v)} options={[{ value: 'off', label: 'No' }, { value: 'soft', label: 'Suave' }, { value: 'normal', label: 'Normal' }, { value: 'strong', label: 'Fuerte' }]} />
              </div>
              <div className="space-y-1.5">
                <div className="text-sm font-medium">Quitar el ruido de la imagen</div>
                <Segmented<ImageNoise> label="Quitar el ruido de la imagen" fill value={choice.imageNoise} onChange={(v) => set('imageNoise', v)} options={[{ value: 'off', label: 'No' }, { value: 'light', label: 'Ligero' }, { value: 'strong', label: 'Fuerte' }]} />
              </div>
            </>
          ) : null}
        </div>
        {picked ? <p className="text-xs text-muted-foreground tabular">{input ? `${timeText(jobs.estimate(input))} · ` : ''}{picked.video ? 'sale un MP4 con el mismo tamaño y fotogramas' : 'sale con el mismo formato que el original'}, junto al original, como «{baseName(picked.path).replace(/(\.[^.]+)?$/, ' (limpio)$1')}».</p> : null}
        <PowerOption className="border-t border-border pt-4" />
      </div>
    </PanelShell>
  );
}

/** «Limpiar un archivo»: audio or video, no film needed. */
export function CleanDialog(): React.JSX.Element {
  const { cleanOpen, setCleanOpen } = useJobs();
  return (
    <Dialog open={cleanOpen} onOpenChange={setCleanOpen}>
      <DialogContent title="Limpiar un archivo" description="Quita ruido, estabiliza o iguala el volumen de un audio o un vídeo." bodyClassName="flex min-h-0 flex-1 flex-col" className="flex h-[min(640px,calc(100vh-48px))] w-[min(580px,calc(100vw-48px))] flex-col" data-testid="clean-dialog">
        {cleanOpen ? <CleanBody onClose={() => setCleanOpen(false)} /> : null}
      </DialogContent>
    </Dialog>
  );
}
