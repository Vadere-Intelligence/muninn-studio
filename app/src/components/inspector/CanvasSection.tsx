import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { choiceClass, Section } from '@/components/inspector/parts';
import { friendlyError } from '@/lib/errors';
import { cancellable, changeProject } from '@/lib/projectWork';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import { Segmented } from '@/components/ui/segmented';
import type { ProjectReply, ReframeMode } from '@/lib/types';
import { cn } from '@/lib/utils';
import { t, useT } from '@/lib/i18n';

export const CANVASES: { id: string; w: number; h: number }[] = [
  { id: '16:9', w: 16, h: 9 },
  { id: '9:16', w: 9, h: 16 },
  { id: '1:1', w: 1, h: 1 },
  { id: '4:5', w: 4, h: 5 },
  { id: '4:3', w: 4, h: 3 },
  { id: '21:9', w: 21, h: 9 },
];

/** The name and the hint of a canvas shape. */
function canvasText(id: string): { label: string; hint: string } | null {
  switch (id) {
    case '16:9':
      return { label: t('inspector.canvas.horizontal'), hint: t('inspector.canvas.horizontalHint') };
    case '9:16':
      return { label: t('inspector.canvas.vertical'), hint: t('inspector.canvas.verticalHint') };
    case '1:1':
      return { label: t('inspector.canvas.square'), hint: t('inspector.canvas.squareHint') };
    case '4:5':
      return { label: t('inspector.canvas.portrait'), hint: t('inspector.canvas.portraitHint') };
    case '4:3':
      return { label: t('inspector.canvas.classic'), hint: t('inspector.canvas.classicHint') };
    case '21:9':
      return { label: t('inspector.canvas.cinema'), hint: t('inspector.canvas.cinemaHint') };
    default:
      return null;
  }
}

/** The shape of the whole film. The picture, the camera moves, the safe area of the texts and the export all follow it. */
export function canvasOf(output: { width: number; height: number }): string {
  const ratio = output.width / Math.max(1, output.height);
  const found = CANVASES.find((c) => Math.abs(ratio / (c.w / c.h) - 1) < 0.01);
  return found?.id ?? 'custom';
}

export function reframeOptions(): { value: ReframeMode; label: string; hint: string }[] {
  return [
    { value: 'smart', label: t('inspector.canvas.smart'), hint: t('inspector.canvas.smartHint') },
    { value: 'centre', label: t('inspector.canvas.centre'), hint: t('inspector.canvas.centreHint') },
    { value: 'bands', label: t('inspector.canvas.bands'), hint: t('inspector.canvas.bandsHint') },
  ];
}

/** Puts the film in another shape (or only changes how what does not fit is cut) and adopts the result as one undoable edit. */
export async function applyCanvas(session: Session, aspect: string, reframe?: ReframeMode, title = t('inspector.canvas.fitting')): Promise<void> {
  await changeProject(session, { title }, async (base, notice) => (await cancellable(notice, rpc<ProjectReply>('canvas.set', { project: base, aspect, reframe }))).project);
}

export function CanvasSection({ session }: { session: Session }): React.JSX.Element {
  const { t } = useT();
  const current = canvasOf(session.project.output);
  const [busy, setBusy] = useState(false);

  const choose = async (id: string): Promise<void> => {
    if (id === current || busy) {
      return;
    }
    setBusy(true);
    try {
      const portrait = (CANVASES.find((c) => c.id === id)?.h ?? 0) > (CANVASES.find((c) => c.id === id)?.w ?? 0);
      await applyCanvas(session, id, session.current().reframe ?? (portrait ? 'smart' : undefined));
      toast.success(t('inspector.canvas.filmIn', { format: id }), { description: t('inspector.canvas.filmInHint'), action: { label: t('common.undo'), onClick: session.undoAction() } });
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('inspector.canvas.formatFailed'), { description: friendlyError(e) });
      }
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
    try {
      await applyCanvas(session, current === 'custom' ? '16:9' : current, mode, t('inspector.canvas.following'));
      toast.success(t('inspector.canvas.done'), { action: { label: t('common.undo'), onClick: session.undoAction() } });
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('inspector.canvas.cropFailed'), { description: friendlyError(e) });
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <Section title={t('inspector.canvas.title')} hint={canvasText(current)?.hint ?? t('inspector.canvas.custom')}>
      <div role="radiogroup" aria-label={t('inspector.canvas.title')} className="grid grid-cols-3 gap-1.5" data-testid="canvas-picker">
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
              <span className="sr-only">{canvasText(c.id)?.label}</span>
            </button>
          );
        })}
      </div>
      <div className="space-y-1.5 pt-1" data-testid="reframe-picker">
        <p className="text-xs text-muted-foreground">{t('inspector.canvas.misfit')}</p>
        <Segmented<ReframeMode>
          label={t('inspector.canvas.misfitLabel')}
          className="w-full [&>button]:flex-1 [&>button]:px-1 [&>button]:text-xs"
          value={reframe}
          onChange={(m) => void chooseReframe(m)}
          options={reframeOptions().map((o) => ({ value: o.value, label: o.label }))}
        />
        <p className="text-xs text-muted-foreground">{reframeOptions().find((o) => o.value === reframe)?.hint}</p>
      </div>
    </Section>
  );
}
