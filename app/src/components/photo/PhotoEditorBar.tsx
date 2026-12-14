import { ChevronLeft, ChevronRight, Redo2, Undo2, X } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { useT } from '@/lib/i18n';

interface Props {
  /** «Escena 3 de 12». */
  subtitle: string;
  canUndo: boolean;
  canRedo: boolean;
  onUndo: () => void;
  onRedo: () => void;
  /** The previous / next photo of the film, when there is one. */
  onPrev: (() => void) | null;
  onNext: (() => void) | null;
  onClose: () => void;
}

/** The top bar of the big photo editor: back to the editor, undo / redo (the editor's own history), previous / next photo and a reminder of the gestures. */
export function PhotoEditorBar({ subtitle, canUndo, canRedo, onUndo, onRedo, onPrev, onNext, onClose }: Props): React.JSX.Element {
  const { t } = useT();
  return (
    <div className="flex h-14 shrink-0 items-center gap-2 px-4" data-testid="photo-editor-bar">
      <Tip label={t('editor.photo.close')} shortcut="Esc">
        <Button variant="ghost" size="icon" className="size-9" onClick={onClose} aria-label={t('editor.photo.close')} data-testid="photo-editor-close">
          <X />
        </Button>
      </Tip>
      <div className="min-w-0">
        <h2 className="truncate font-display text-lg font-semibold tracking-tight">{t('editor.photo.title')}</h2>
        <p className="-mt-0.5 truncate text-xs text-muted-foreground">{subtitle}</p>
      </div>
      <div className="ml-3 flex items-center gap-1">
        <Tip label={t('editor.photo.prev')}>
          <Button variant="ghost" size="icon" className="size-9" onClick={onPrev ?? undefined} disabled={!onPrev} aria-label={t('editor.photo.prev')} data-testid="photo-editor-prev">
            <ChevronLeft />
          </Button>
        </Tip>
        <Tip label={t('editor.photo.next')}>
          <Button variant="ghost" size="icon" className="size-9" onClick={onNext ?? undefined} disabled={!onNext} aria-label={t('editor.photo.next')} data-testid="photo-editor-next">
            <ChevronRight />
          </Button>
        </Tip>
      </div>
      <p className="ml-auto hidden min-w-0 truncate text-xs text-muted-foreground lg:block">{t('editor.photo.hint')}</p>
      <div className="flex items-center gap-1">
        <Tip label={t('common.undo')} shortcut="Ctrl+Z">
          <Button variant="ghost" size="icon" className="size-9" onClick={onUndo} disabled={!canUndo} aria-label={t('common.undo')}>
            <Undo2 />
          </Button>
        </Tip>
        <Tip label={t('common.redo')} shortcut={t('editor.header.redoKeys')}>
          <Button variant="ghost" size="icon" className="size-9" onClick={onRedo} disabled={!canRedo} aria-label={t('common.redo')}>
            <Redo2 />
          </Button>
        </Tip>
      </div>
    </div>
  );
}
