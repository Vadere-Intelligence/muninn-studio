import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { Section } from '@/components/inspector/parts';
import { errorMessage, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { ProjectReply } from '@/lib/types';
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
      const reply = await rpc<ProjectReply>('canvas.set', { project: session.project, aspect: id }).promise;
      session.adopt(reply.project);
      toast.success(`Película en ${id}`, { id: t, description: 'El zoom de cada foto vuelve a seguir las caras.', action: { label: 'Deshacer', onClick: () => session.undo() } });
    } catch (e) {
      toast.error('No se ha podido cambiar el formato', { id: t, description: errorMessage(e) });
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
              className={cn('flex h-[68px] flex-col items-center justify-center gap-1.5 rounded-lg px-1 text-xs transition-colors disabled:opacity-60', on ? 'bg-raised text-foreground shadow-[0_0_0_1.5px_var(--accent)]' : 'text-muted-foreground hover:bg-raised/60 hover:text-foreground')}
            >
              <span aria-hidden className={cn('block rounded-[3px] border-2', on ? 'border-accent bg-accent/25' : 'border-muted-foreground/70')} style={{ width: Math.max(8, c.w * scale), height: Math.max(8, c.h * scale) }} />
              <span className="font-medium leading-none">{c.id}</span>
              <span className="sr-only">{c.label}</span>
            </button>
          );
        })}
      </div>
    </Section>
  );
}
