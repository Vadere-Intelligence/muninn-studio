import { ArrowLeftRight, Columns2, Link2, Unlink } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { choiceClass, Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { friendlyError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { changeProject } from '@/lib/projectWork';
import { canJoinNext, companionId, joinWithNext, splitPair, swapPair } from '@/lib/pair';
import { fileUrl } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Clip } from '@/lib/types';
import { cn } from '@/lib/utils';

export type PairSide = 'left' | 'right';

/** The two photos of a diptych as small pictures: tap one to edit its framing and look below. */
function Halves({ session, clip, side, onSide }: { session: Session; clip: Clip; side: PairSide; onSide: (s: PairSide) => void }): React.JSX.Element {
  const { t } = useT();
  const { preview } = session;
  const items: { id: PairSide; label: string; src: string | null }[] = [
    { id: 'left', label: t('inspector.pair.left'), src: preview.thumbnails[clip.id] ?? null },
    { id: 'right', label: t('inspector.pair.right'), src: preview.thumbnails[companionId(clip.id)] ?? null },
  ];
  return (
    <div className="grid grid-cols-2 gap-2" role="radiogroup" aria-label={t('inspector.pair.which')}>
      {items.map((item) => (
        <button
          key={item.id}
          type="button"
          role="radio"
          aria-checked={side === item.id}
          data-testid={`pair-half-${item.id}`}
          onClick={() => onSide(item.id)}
          className={cn('flex flex-col gap-1.5 rounded-xl p-1.5 text-left text-xs outline-offset-2', choiceClass(side === item.id))}
        >
          <span className="relative block aspect-[4/5] w-full overflow-hidden rounded-lg bg-raised">{item.src ? <img src={fileUrl(item.src)} alt="" className="size-full object-cover" draggable={false} /> : null}</span>
          <span className="px-0.5 font-medium">{item.label}</span>
        </button>
      ))}
    </div>
  );
}

/**
 * «Dos fotos en una escena». A diptych shows its two photos (choose which one the framing and the look below belong to) and the buttons to swap the
 * sides or split it into two scenes; a single portrait photo whose next scene is also a portrait photo offers to join them.
 */
export function PairSection({ session, clip, index, side, onSide, actions = true }: { session: Session; clip: Clip; index: number; side: PairSide; onSide: (s: PairSide) => void; actions?: boolean }): React.JSX.Element | null {
  const { t } = useT();
  const [busy, setBusy] = useState(false);
  const joinable = !clip.pair && canJoinNext(session.project, index);
  if (!clip.pair && !joinable) {
    return null;
  }

  const run = async (work: (base: ReturnType<Session['current']>) => Promise<ReturnType<Session['current']>>, done: string): Promise<void> => {
    if (busy) {
      return;
    }
    setBusy(true);
    try {
      await changeProject(session, { title: t('common.applyingChange') }, async (base) => {
        const next = await work(base);
        onSide('left');
        return next;
      });
      toast.success(done, { action: { label: t('common.undo'), onClick: session.undoAction() } });
    } catch (e) {
      toast.error(t('inspector.pair.failed'), { description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };

  if (!clip.pair) {
    return (
      <Section title={t('inspector.pair.joinTitle')} hint={t('inspector.pair.joinHint')}>
        <Button variant="secondary" className="w-full" disabled={busy} onClick={() => void run((base) => joinWithNext(base, clip.id), t('inspector.pair.joined'))} data-testid="pair-join">
          <Link2 /> {t('inspector.pair.join')}
        </Button>
      </Section>
    );
  }

  return (
    <Section title={t('inspector.pair.title')} hint={actions ? t('inspector.pair.hint') : t('inspector.pair.hintLook')}>
      <Halves session={session} clip={clip} side={side} onSide={onSide} />
      {actions ? (
        <div className="flex gap-2">
          <Button variant="secondary" className="min-w-0 flex-1 px-2" disabled={busy} onClick={() => void run((base) => swapPair(base, clip.id), t('inspector.pair.swapped'))} data-testid="pair-swap">
            <ArrowLeftRight /> {t('inspector.pair.swap')}
          </Button>
          <Button variant="secondary" className="min-w-0 flex-1 px-2" disabled={busy} onClick={() => void run((base) => splitPair(base, clip.id), t('inspector.pair.splitDone'))} data-testid="pair-split">
            <Unlink /> {t('inspector.pair.separate')}
          </Button>
        </div>
      ) : null}
    </Section>
  );
}

/** Icon of the film setting «Juntar fotos verticales». */
export const PairIcon = Columns2;
