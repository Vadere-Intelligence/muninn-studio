import { X } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Popover, PopoverCloseButton, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';

/** Songs named outright; the others are a click away. */
const NAMED = 3;

const LINK = 'shrink-0 rounded font-medium text-accent-text hover:underline focus-visible:outline-2 focus-visible:outline-accent';

/** The first songs, in one line however long their names are. */
function Named({ titles }: { titles: string[] }): React.JSX.Element {
  return (
    <span className="min-w-0 truncate text-muted-foreground" title={titles.length <= NAMED ? titles.join(' · ') : undefined}>
      {titles.slice(0, NAMED).join(' · ')}
      {titles.length > NAMED ? '…' : ''}
    </span>
  );
}

function All({ titles, className }: { titles: string[]; className?: string }): React.JSX.Element {
  const { t } = useT();
  return (
    // (a list that scrolls has to be reachable with the keyboard)
    <ul tabIndex={0} aria-label={t('music.leftOut.list')} className={cn('space-y-1 overflow-y-auto break-words rounded text-xs focus-visible:outline-2 focus-visible:outline-accent', className)}>
      {titles.map((title, i) => (
        <li key={i}>{title}</li>
      ))}
    </ul>
  );
}

/** Where there is no room to unfold the list: how many songs are left out and the first ones, with all of them in a popover. */
export function LeftOutLines({ text, titles }: { text: string; titles: string[] }): React.JSX.Element {
  const { t } = useT();
  return (
    <div className="space-y-1">
      <div className="flex items-baseline justify-between gap-3">
        <p>{text}</p>
        {titles.length > 1 ? (
          <Popover>
            <PopoverTrigger className={LINK}>{t('music.leftOut.all', { count: titles.length })}</PopoverTrigger>
            <PopoverContent side="top" align="end" aria-label={t('music.leftOut.list')} className="flex max-h-[min(360px,var(--radix-popover-content-available-height))] w-[340px] flex-col gap-2 p-4">
              <div className="flex items-center justify-between gap-3">
                <h3 className="text-sm font-semibold">{t('music.leftOut.list')}</h3>
                <PopoverCloseButton />
              </div>
              <All titles={titles} />
            </PopoverContent>
          </Popover>
        ) : null}
      </div>
      {/* a short window keeps the room for the songs that do play */}
      <p className={cn('flex', titles.length > 1 && '[@media(max-height:800px)]:hidden')}>
        <Named titles={titles} />
      </p>
    </div>
  );
}

interface NoticeProps {
  text: string;
  titles: string[];
  open: boolean;
  onToggle: () => void;
  onLengthen: () => void;
  onClose: () => void;
}

/** The notice of the editor: how many songs did not fit, the first ones, the rest if asked for (`open`), and the way to make room for them. */
export function LeftOutNotice({ text, titles, open, onToggle, onLengthen, onClose }: NoticeProps): React.JSX.Element {
  const { t } = useT();
  return (
    <div data-testid="songs-left-out" className="space-y-2.5 text-sm">
      <div className="flex items-start justify-between gap-3">
        <p className="font-medium">{text}</p>
        <Button variant="ghost" size="icon" className="-mr-2 -mt-1.5 size-8 shrink-0" onClick={onClose} aria-label={t('common.close')}>
          <X />
        </Button>
      </div>
      {open ? <All titles={titles} className="max-h-40" /> : <p className="flex text-xs"><Named titles={titles} /></p>}
      <div className="flex items-center gap-4">
        <Button variant="primary" className="h-8 px-3" onClick={onLengthen}>
          {t('editor.toast.lengthen')}
        </Button>
        {titles.length > 1 ? (
          <button type="button" aria-expanded={open} className={cn(LINK, 'text-xs')} onClick={onToggle}>
            {open ? t('music.leftOut.hide') : t('music.leftOut.all', { count: titles.length })}
          </button>
        ) : null}
      </div>
    </div>
  );
}
