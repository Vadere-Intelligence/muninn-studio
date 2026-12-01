import { CheckCircle2, FolderOpen } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { clock } from '@/lib/format';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project } from '@/lib/types';

type Phase = { name: 'config' } | { name: 'running'; stage: string; done: number; total: number; fps: number; started: number } | { name: 'done'; path: string; seconds: number } | { name: 'error'; message: string };

export function ExportDialog({ open, onOpenChange, project }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project }): React.JSX.Element {
  const [resolution, setResolution] = useState<'1080p' | '2160p'>('1080p');
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const call = useRef<{ cancel: () => void } | null>(null);

  useEffect(() => {
    if (open) {
      setPhase({ name: 'config' });
    }
  }, [open]);

  const start = async (): Promise<void> => {
    const out = await window.muninn.pickExportPath(project.name || 'Mi película');
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'preparing', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ videoPath: string; seconds: number }>('render.start', { project, out, resolution, hw: info.hw }, (p: ProgressEvent) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      setPhase({ name: 'done', path: r.videoPath, seconds: (Date.now() - started) / 1000 });
      toast.success('Película exportada');
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'config' });
        toast('Exportación cancelada');
      } else {
        setPhase({ name: 'error', message: errorMessage(e) });
      }
    }
  };

  const running = phase.name === 'running';
  const fraction = phase.name === 'running' ? (phase.stage === 'rendering' && phase.total > 0 ? 0.1 + 0.88 * (phase.done / phase.total) : phase.stage === 'preparing' && phase.total > 0 ? 0.1 * (phase.done / phase.total) : phase.stage === 'done' ? 1 : 0.02) : 0;
  const eta = phase.name === 'running' && phase.stage === 'rendering' && phase.fps > 0 ? (phase.total - phase.done) / phase.fps : null;

  return (
    <Dialog open={open} onOpenChange={(o) => (running ? undefined : onOpenChange(o))}>
      <DialogContent title={phase.name === 'done' ? 'Tu película está lista' : running ? 'Creando tu película' : 'Exportar película'} description={phase.name === 'config' ? 'Se guarda como un vídeo MP4 que se ve en cualquier sitio.' : undefined} closable={!running}>
        {phase.name === 'config' ? (
          <div className="space-y-6">
            <div className="space-y-2">
              <div className="text-sm font-medium">Calidad</div>
              <Segmented
                label="Calidad"
                value={resolution}
                onChange={setResolution}
                options={[
                  { value: '1080p', label: 'Full HD' },
                  { value: '2160p', label: '4K' },
                ]}
              />
              <p className="text-xs text-muted-foreground">{resolution === '1080p' ? 'Pantalla de 1920 × 1080. Rápido y ligero.' : 'Pantalla de 3840 × 2160. Más nítido, pero tarda más y pesa más.'}</p>
            </div>
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => onOpenChange(false)}>
                Ahora no
              </Button>
              <Button variant="primary" onClick={() => void start()}>
                Elegir dónde guardar
              </Button>
            </div>
          </div>
        ) : null}
        {phase.name === 'running' ? (
          <div className="space-y-5">
            <div>
              <p className="font-medium" aria-live="polite">
                {phase.stage === 'rendering' ? 'Dibujando las imágenes…' : 'Preparando las fotos y los vídeos…'}
              </p>
              <p className="text-sm text-muted-foreground tabular">
                {phase.stage === 'rendering' ? `Imagen ${phase.done} de ${phase.total}${eta !== null ? ` · quedan unos ${clock(eta)}` : ''}` : phase.total > 0 ? `${phase.done} de ${phase.total}` : 'Un momento…'}
              </p>
            </div>
            <Progress value={fraction} label="Progreso de la exportación" />
            <div className="flex justify-end">
              <Button variant="ghost" onClick={() => call.current?.cancel()}>
                Cancelar
              </Button>
            </div>
          </div>
        ) : null}
        {phase.name === 'done' ? (
          <div className="space-y-6">
            <div className="flex items-start gap-3">
              <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
              <div className="min-w-0">
                <p className="break-all text-sm select-text">{phase.path}</p>
                <p className="text-sm text-muted-foreground">Ha tardado {clock(phase.seconds)}.</p>
              </div>
            </div>
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => onOpenChange(false)}>
                Cerrar
              </Button>
              <Button variant="primary" onClick={() => window.muninn.showInFolder(phase.path)}>
                <FolderOpen /> Abrir carpeta
              </Button>
            </div>
          </div>
        ) : null}
        {phase.name === 'error' ? (
          <div className="space-y-6">
            <p className="text-sm text-destructive select-text">No se ha podido crear la película. {phase.message}</p>
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => onOpenChange(false)}>
                Cerrar
              </Button>
              <Button variant="secondary" onClick={() => setPhase({ name: 'config' })}>
                Volver a intentarlo
              </Button>
            </div>
          </div>
        ) : null}
      </DialogContent>
    </Dialog>
  );
}
