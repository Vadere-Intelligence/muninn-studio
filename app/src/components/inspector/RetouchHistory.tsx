import { Columns2, Redo2, Undo2, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useMemo, useRef } from 'react';
import { toast } from 'sonner';
import type { LiveLook } from '@/components/inspector/LookSection';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { isCompanionId, sceneClips } from '@/lib/pair';
import { beforeAfter, historyOf, jumpTo, redoStep, removeStep, setRetouches, stepLabel, SERVER_KINDS, undoStep, type RetouchHistory as History } from '@/lib/retouchHistory';
import type { Session } from '@/lib/session';
import { cn } from '@/lib/utils';
import { getSplit, setCompareStep, stopCompareStep, useCompareStep, useSplitView } from '@/lib/splitView';
import { getLocale, useT } from '@/lib/i18n';
import type { Look } from 'muninn-renderer';

export interface RetouchHistoryProps {
  session: Session;
  /** The photo: a scene id, or the right photo of a diptych (`<scene>#pair`). */
  sceneId: string;
  /** The live preview of the editor (to show a step at once and its before / after with the divider); without it the history still works. */
  live?: LiveLook | null;
  className?: string;
}

function timeOf(iso: string): string {
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? '' : d.toLocaleTimeString(getLocale(), { hour: '2-digit', minute: '2-digit' });
}

/**
 * «Historial de retoques» of one photo: every retouch as a step, oldest first. A click on a step puts the photo at that point (the later steps can be
 * redone until another retouch is made), a step can be taken out on its own, and the before / after of a step shows, with the divider over the preview,
 * the photo just before that step against the photo with it. Self-contained: the inspector mounts it, and so can the full-screen photo editor.
 */
export const RetouchHistory = React.memo(RetouchHistoryView);

function RetouchHistoryView({ session, sceneId, live, className }: RetouchHistoryProps): React.JSX.Element | null {
  const { t } = useT();
  const film = session.project.films[0];
  const clip = film ? sceneClips(film).find((c) => c.id === sceneId) : undefined;
  const look = clip?.look;
  const retouches = clip?.retouches;
  const history: History | null = useMemo(() => (clip ? historyOf(look, retouches) : null), [clip ? 1 : 0, look, retouches]); // eslint-disable-line react-hooks/exhaustive-deps
  // The comparison of a step uses the one divider of the editor (the handle over the picture moves it): there is one comparison at a time,
  // and «Antes / después» of the look editor ends this one (R1-6).
  const [split] = useSplitView();
  const stepId = useCompareStep();
  const compare = stepId !== null && split !== null && history?.steps.some((s) => s.id === stepId) ? { id: stepId, split } : null;
  const pair = isCompanionId(sceneId) || !!clip?.pair;
  const compareId = compare?.id ?? null;
  const pairs = useMemo(() => (compareId && history ? beforeAfter(history, compareId) : null), [compareId, history]);

  // The before / after goes to the preview while it is on, and comes off when it ends or the panel goes away.
  const liveRef = useRef(live);
  liveRef.current = live;
  const showing = useRef(false);
  useEffect(() => {
    const view = liveRef.current?.view;
    if (!view) {
      return;
    }
    if (compare && pairs) {
      view({ split: compare.split, step: { clip: sceneId, before: pairs.before, after: pairs.after } });
      showing.current = true;
    } else if (showing.current) {
      view({ step: null, split: getSplit() });
      showing.current = false;
    }
  }, [compare?.id, compare?.split, sceneId, pairs]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(
    () => () => {
      if (showing.current) {
        liveRef.current?.view?.({ step: null });
        stopCompareStep();
      }
    },
    [],
  );
  // A step that is gone (removed, or undone by the editor's own undo), or of another photo, closes its comparison.
  useEffect(() => {
    if (stepId !== null && history && !history.steps.some((s) => s.id === stepId)) {
      stopCompareStep();
    }
  }, [stepId, history]);

  if (!clip || !history || (clip.kind !== 'photo' && clip.kind !== 'video')) {
    return null;
  }

  const apply = (result: { history: History; look: Look | null }): void => {
    session.edit((p) => setRetouches(p, sceneId, result), { kind: 'none' });
    // the preview shows it at once (the new preview replaces it when it is ready); the right photo of a diptych waits for the new preview
    if (!isCompanionId(sceneId)) {
      live?.set({ clips: { [sceneId]: result.look } });
    }
  };
  const remove = (id: string): void => {
    const step = history.steps.find((s) => s.id === id);
    apply(removeStep(history, id));
    if (step) {
      toast(t('inspector.history.removed', { name: stepLabel(step) }), { action: { label: t('common.undo'), onClick: session.undoAction() } });
    }
  };
  const comparing = compare ? history.steps.find((s) => s.id === compare.id) : undefined;

  return (
    <Section title={t('inspector.history.title')} hint={history.steps.length > 0 ? t('inspector.history.hint') : undefined} className={cn('space-y-2', className)}>
      <div className="flex items-center gap-1.5" data-testid="retouch-history-bar">
        <span className="min-w-0 flex-1 text-xs text-muted-foreground">{history.steps.length > 0 ? t('inspector.history.steps', { count: history.position }) : t('inspector.history.empty')}</span>
        <Tip label={t('inspector.history.undo')}>
          <Button variant="ghost" size="icon" aria-label={t('inspector.history.undo')} disabled={history.position === 0} onClick={() => apply(undoStep(history))} data-testid="retouch-undo">
            <Undo2 />
          </Button>
        </Tip>
        <Tip label={t('inspector.history.redo')}>
          <Button variant="ghost" size="icon" aria-label={t('inspector.history.redo')} disabled={history.position >= history.steps.length} onClick={() => apply(redoStep(history))} data-testid="retouch-redo">
            <Redo2 />
          </Button>
        </Tip>
      </div>
      {history.steps.length > 0 ? (
        <ol className="space-y-0.5" data-testid="retouch-history">
          <li>
            <button
              type="button"
              className={cn('flex min-h-9 w-full items-center gap-2 rounded-md px-2 text-left text-sm hover:bg-raised/60', history.position === 0 && 'bg-accent/15 font-medium text-accent-text')}
              aria-current={history.position === 0 ? 'step' : undefined}
              onClick={() => apply(jumpTo(history, 0))}
              data-testid="retouch-step-original"
            >
              <span className="size-2 shrink-0 rounded-full border border-muted-foreground" aria-hidden="true" />
              {t('inspector.history.original')}
            </button>
          </li>
          {history.steps.map((step, i) => {
            const name = stepLabel(step);
            const applied = i < history.position;
            const current = i === history.position - 1;
            const server = SERVER_KINDS.has(step.kind);
            return (
              <li key={step.id} className={cn('group flex items-center gap-0.5 rounded-md', current && 'bg-accent/15', compare?.id === step.id && 'ring-1 ring-accent')} data-testid="retouch-step" data-applied={applied}>
                <Tip label={applied ? t('inspector.history.goTo', { name }) : t('inspector.history.redoable')}>
                  <button
                    type="button"
                    className={cn('flex min-h-9 min-w-0 flex-1 items-center gap-2 rounded-md px-2 text-left text-sm hover:bg-raised/60', current && 'font-medium text-accent-text', !applied && 'text-muted-foreground/70 line-through decoration-muted-foreground/40')}
                    aria-current={current ? 'step' : undefined}
                    onClick={() => apply(jumpTo(history, i + 1))}
                  >
                    <span className={cn('size-2 shrink-0 rounded-full', applied ? 'bg-accent' : 'border border-muted-foreground/60')} aria-hidden="true" />
                    <span className="min-w-0 flex-1 truncate">{name}</span>
                    <span className="shrink-0 text-xs tabular-nums text-muted-foreground">{timeOf(step.at)}</span>
                  </button>
                </Tip>
                {live?.view ? (
                  <Tip label={server ? t('inspector.history.compareServer') : pair ? t('inspector.history.comparePair') : t('inspector.history.compare')}>
                    <span>
                      <Button
                        variant={compare?.id === step.id ? 'primary' : 'ghost'}
                        size="icon"
                        className="size-8"
                        aria-label={t('inspector.history.compare')}
                        aria-pressed={compare?.id === step.id}
                        disabled={server || pair}
                        onClick={() => (compare?.id === step.id ? stopCompareStep() : setCompareStep(step.id))}
                        data-testid="retouch-compare"
                      >
                        <Columns2 />
                      </Button>
                    </span>
                  </Tip>
                ) : null}
                <Tip label={t('inspector.history.remove')}>
                  <Button variant="ghost" size="icon" className="size-8 opacity-60 group-hover:opacity-100" aria-label={t('inspector.history.remove')} onClick={() => remove(step.id)} data-testid="retouch-remove">
                    <X />
                  </Button>
                </Tip>
              </li>
            );
          })}
        </ol>
      ) : null}
      {compare && comparing ? (
        <div className="space-y-1 rounded-lg bg-raised/60 p-2.5" data-testid="retouch-compare-panel">
          <div className="flex items-center gap-2">
            <p className="min-w-0 flex-1 truncate text-xs font-medium">{t('inspector.history.comparing', { name: stepLabel(comparing) })}</p>
            <Tip label={t('inspector.history.compareStop')}>
              <Button variant="ghost" size="icon" className="size-7" aria-label={t('inspector.history.compareStop')} onClick={() => stopCompareStep()}>
                <X />
              </Button>
            </Tip>
          </div>
          <p className="text-xs text-muted-foreground">{t('inspector.history.dragLine')}</p>
        </div>
      ) : null}
    </Section>
  );
}
