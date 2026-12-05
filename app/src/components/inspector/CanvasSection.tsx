import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { choiceClass, Section } from '@/components/inspector/parts';
import { friendlyError } from '@/lib/errors';
import { rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import { Segmented } from '@/components/ui/segmented';
import type { ProjectReply, ReframeMode } from '@/lib/types';
import { cn } from '@/lib/utils';

export const CANVASES: { id: string; label: string; hint: string; w: number; h: number }[] = [
  { id: '16:9', label: 'Horizontal', hint: 'Tele y ordenador', w: 16, h: 9 },
  { id: '9:16', label: 'Vertical', hint: 'Móvil, historias y reels', w: 9, h: 16 },
  { id: '1:1', label: 'Cuadrado', hint: 'Publicaciones', w: 1, h: 1 },
  { id: '4:5', label: 'Retrato', hint: 'Publicaciones altas', w: 4, h: 5 },
  { id: '4:3', label: 'Clásico', hint: 'Pantallas antiguas', w: 4, h: 3 },
  { id: '21:9', label: 'Cine', hint: 'Panorámico, con barras', w: 21, h: 9 },
];

/** The shape of the whole film. The picture, the camera moves, the safe area of the texts and the export all follow it. */
export function canvasOf(output: { width: number; height: number }): string {
  const ratio = output.width / Math.max(1, output.height);
  const found = CANVASES.find((c) => Math.abs(ratio / (c.w / c.h) - 1) < 0.01);
  return found?.id ?? 'custom';
}

export const REFRAME_OPTIONS: { value: ReframeMode; label: string; hint: string }[] = [
  { value: 'smart', label: 'Recorte inteligente', hint: 'Recorta siguiendo a las personas y lo importante, con un movimiento suave.' },
  { value: 'centre', label: 'Centro', hint: 'Recorta siempre por el centro de la imagen.' },
  { value: 'bands', label: 'Con bandas', hint: 'Se ve entera, con franjas de fondo desenfocado.' },
];

/** Puts the film in another shape (or only changes how what does not fit is cut) and adopts the result as one undoable edit. */
export async function applyCanvas(session: Session, aspect: string, reframe?: ReframeMode): Promise<void> {
  const base = session.current();
  const reply = await rpc<ProjectReply>('canvas.set', { project: base, aspect, reframe }).promise;
  session.adopt(reply.project, base);
}

export function CanvasSection({ session }: { session: Session }): React.JSX.Element {
  const current = canvasOf(session.project.output);
  const [busy, setBusy] = useState(false);

  const choose = async (id: string): Promise<void> => {
    if (id === current || busy) {
      return;
    }
    setBusy(true);
    const t = toast.loading('Ajustando las fotos al nuevo formato…');
    try {
      const portrait = (CANVASES.find((c) => c.id === id)?.h ?? 0) > (CANVASES.find((c) => c.id === id)?.w ?? 0);
      await applyCanvas(session, id, session.current().reframe ?? (portrait ? 'smart' : undefined));
      toast.success(`Película en ${id}`, { id: t, description: 'El recorte sigue a las personas y el zoom de cada foto, a las caras.', action: { label: 'Deshacer', onClick: session.undoAction() } });
    } catch (e) {
      toast.error('No se ha podido cambiar el formato', { id: t, description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };

  const reframe: ReframeMode = session.project.reframe ?? 'bands';
  const chooseReframe = async (mode: ReframeMode): Promise<void> => {
    if (mode === reframe || busy) {
      return;
    }
    setBusy(true);
    const t = toast.loading('Siguiendo a las personas de cada escena…');
    try {
      await applyCanvas(session, current === 'custom' ? '16:9' : current, mode);
      toast.success('Hecho', { id: t, action: { label: 'Deshacer', onClick: session.undoAction() } });
    } catch (e) {
      toast.error('No se ha podido cambiar el recorte', { id: t, description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <Section title="Formato de la película" hint={CANVASES.find((c) => c.id === current)?.hint ?? 'Tamaño propio'}>
      <div role="radiogroup" aria-label="Formato de la película" className="grid grid-cols-3 gap-1.5" data-testid="canvas-picker">
        {CANVASES.map((c) => {
          const on = c.id === current;
          const scale = 22 / Math.max(c.w, c.h);
          return (
            <button
              key={c.id}
              type="button"
              role="radio"
              aria-checked={on}
              disabled={busy}
              onClick={() => void choose(c.id)}
              data-testid={`canvas-${c.id}`}
              className={cn('flex h-[68px] flex-col items-center justify-center gap-1.5 rounded-lg px-1 text-xs disabled:opacity-60', choiceClass(on))}
            >
              <span aria-hidden className={cn('block rounded-[3px] border-2', on ? 'border-accent bg-accent/25' : 'border-muted-foreground/70')} style={{ width: Math.max(8, c.w * scale), height: Math.max(8, c.h * scale) }} />
              <span className="font-medium leading-none">{c.id}</span>
              <span className="sr-only">{c.label}</span>
            </button>
          );
        })}
      </div>
      <div className="space-y-1.5 pt-1" data-testid="reframe-picker">
        <p className="text-xs text-muted-foreground">Lo que no tiene la forma de la película:</p>
        <Segmented<ReframeMode>
          label="Qué hacer con lo que no cabe"
          className="w-full [&>button]:flex-1 [&>button]:px-1 [&>button]:text-xs"
          value={reframe}
          onChange={(m) => void chooseReframe(m)}
          options={REFRAME_OPTIONS.map((o) => ({ value: o.value, label: o.label }))}
        />
        <p className="text-xs text-muted-foreground">{REFRAME_OPTIONS.find((o) => o.value === reframe)?.hint}</p>
      </div>
    </Section>
  );
}
