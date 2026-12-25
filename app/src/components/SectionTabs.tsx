import { ArrowLeft, ArrowRight, Ellipsis, PenLine, Plus, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Tip } from '@/components/ui/tooltip';
import { clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { useSectionLengths, useSectionPicture } from '@/lib/sectionInfo';
import { moveSection, removeSection, renameSection, sectionName } from '@/lib/sections';
import type { Session } from '@/lib/session';
import type { Film } from '@/lib/types';
import { cn } from '@/lib/utils';

const DRAG_TYPE = 'application/x-muninn-section';
const MENU_ITEM = 'flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-left text-sm transition-colors hover:bg-raised focus-visible:bg-raised disabled:opacity-40 disabled:hover:bg-transparent [&_svg]:size-4 [&_svg]:shrink-0 [&_svg]:text-muted-foreground';

/** The sections of the film, one tab each: the strip, the preview and everything else below are those of the chosen one. Only there with two or more. */
export function SectionTabs({ session, onAdd }: { session: Session; onAdd: () => void }): React.JSX.Element | null {
  const { t } = useT();
  const { document: doc, section, opening } = session;
  const lengths = useSectionLengths(doc);
  const [renaming, setRenaming] = useState<string | null>(null);
  const list = useRef<HTMLDivElement>(null);
  const dragged = useRef<string | null>(null);
  const [over, setOver] = useState<string | null>(null);
  useEffect(() => {
    list.current?.querySelector('[aria-selected=true]')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  }, [section, doc.films.length]);
  if (doc.films.length < 2) {
    return null;
  }
  const nameOf = (id: string): string => sectionName(doc, id, (number) => t('sections.defaultName', { number }));

  const show = (id: string): void => {
    if (id !== section) {
      void session.showSection(id);
    }
  };
  const remove = async (id: string): Promise<void> => {
    const name = nameOf(id);
    await session.editSections((d) => ({ document: removeSection(d, id) }));
    toast(t('sections.removed', { name }), { duration: 12000, action: { label: t('common.undo'), onClick: session.undoAction() } });
  };
  const onKeyDown = (e: React.KeyboardEvent<HTMLDivElement>): void => {
    if ((e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') || !(e.target instanceof HTMLElement) || e.target.getAttribute('role') !== 'tab') {
      return;
    }
    e.preventDefault();
    // the arrows of the editor move the playhead
    e.stopPropagation();
    const tabs = [...(list.current?.querySelectorAll<HTMLElement>('[role=tab]') ?? [])];
    tabs[tabs.indexOf(e.target) + (e.key === 'ArrowRight' ? 1 : -1)]?.focus();
  };

  return (
    <div className="flex h-12 shrink-0 items-center gap-2 px-6 pb-1" data-testid="sections">
      <div ref={list} role="tablist" aria-label={t('sections.title')} onKeyDown={onKeyDown} className="flex min-w-0 items-center gap-1.5 overflow-x-auto [scrollbar-width:none]">
        {doc.films.map((film, i) => (
          <div
            key={film.id}
            role="presentation"
            draggable={renaming !== film.id}
            onDragStart={(e) => {
              dragged.current = film.id;
              e.dataTransfer.setData(DRAG_TYPE, film.id);
              e.dataTransfer.effectAllowed = 'move';
            }}
            onDragOver={(e) => {
              if (dragged.current) {
                e.preventDefault();
                setOver(film.id);
              }
            }}
            onDragEnd={() => {
              dragged.current = null;
              setOver(null);
            }}
            onDrop={(e) => {
              const id = dragged.current;
              dragged.current = null;
              setOver(null);
              if (id) {
                e.preventDefault();
                e.stopPropagation();
                void session.editSections((d) => ({ document: moveSection(d, id, d.films.findIndex((f) => f.id === film.id) - d.films.findIndex((f) => f.id === id)) }));
              }
            }}
            className={cn('flex shrink-0 items-center rounded-lg border transition-colors', (opening ?? section) === film.id ? 'border-accent bg-raised' : 'border-border hover:bg-raised/60', over === film.id && dragged.current !== film.id && 'border-dashed border-accent')}
          >
            {renaming === film.id ? (
              <NameInput
                name={nameOf(film.id)}
                onDone={(name) => {
                  setRenaming(null);
                  if (name) {
                    void session.editSections((d) => ({ document: renameSection(d, film.id, name) }));
                  }
                }}
              />
            ) : (
              <SectionTab film={film} name={nameOf(film.id)} seconds={lengths.get(film.id) ?? null} selected={section === film.id} onShow={() => show(film.id)} onRename={() => setRenaming(film.id)} />
            )}
            {section === film.id && renaming !== film.id ? (
              <SectionMenu
                name={nameOf(film.id)}
                first={i === 0}
                last={i === doc.films.length - 1}
                onRename={() => setRenaming(film.id)}
                onMove={(by) => void session.editSections((d) => ({ document: moveSection(d, film.id, by) }))}
                onRemove={() => void remove(film.id)}
              />
            ) : null}
          </div>
        ))}
      </div>
      <Tip label={t('sections.addTip')}>
        <Button variant="ghost" className="h-9 shrink-0 px-3 text-sm" onClick={onAdd} data-testid="section-add">
          <Plus /> {t('sections.add')}
        </Button>
      </Tip>
    </div>
  );
}

function SectionTab({ film, name, seconds, selected, onShow, onRename }: { film: Film; name: string; seconds: number | null; selected: boolean; onShow: () => void; onRename: () => void }): React.JSX.Element {
  const { t } = useT();
  const picture = useSectionPicture(film);
  const scenes = film.tracks.visual.length;
  const about = [t('sections.scenes', { count: scenes }), seconds ? clock(seconds) : null].filter(Boolean).join(' · ');
  return (
    <button
      type="button"
      role="tab"
      aria-selected={selected}
      tabIndex={selected ? 0 : -1}
      title={selected ? undefined : t('sections.show', { name })}
      onClick={onShow}
      onDoubleClick={selected ? onRename : undefined}
      className="flex h-9 items-center gap-2 rounded-lg pl-1 pr-2.5 text-left focus-visible:outline-2 focus-visible:outline-ring"
    >
      <span className="h-7 w-11 shrink-0 overflow-hidden rounded-md bg-background">{picture ? <img src={picture} alt="" draggable={false} className="size-full object-cover" /> : null}</span>
      <span className="min-w-0">
        <span className={cn('block max-w-[180px] truncate text-sm font-medium leading-4', !selected && 'text-muted-foreground')}>{name}</span>
        <span className="block text-[11px] leading-4 text-muted-foreground tabular">{about}</span>
      </span>
    </button>
  );
}

function NameInput({ name, onDone }: { name: string; onDone: (name: string | null) => void }): React.JSX.Element {
  const { t } = useT();
  const [draft, setDraft] = useState(name);
  const done = useRef(false);
  const finish = (value: string | null): void => {
    if (!done.current) {
      done.current = true;
      onDone(value);
    }
  };
  return (
    <input
      autoFocus
      value={draft}
      aria-label={t('sections.nameLabel')}
      onChange={(e) => setDraft(e.target.value)}
      onFocus={(e) => e.currentTarget.select()}
      onBlur={() => finish(draft)}
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === 'Enter') {
          finish(draft);
        } else if (e.key === 'Escape') {
          finish(null);
        }
      }}
      className="h-9 w-[220px] select-text rounded-lg bg-surface px-3 text-sm font-medium outline-none"
    />
  );
}

function SectionMenu({ name, first, last, onRename, onMove, onRemove }: { name: string; first: boolean; last: boolean; onRename: () => void; onMove: (by: number) => void; onRemove: () => void }): React.JSX.Element {
  const { t } = useT();
  const [open, setOpen] = useState(false);
  const pick = (run: () => void) => () => {
    setOpen(false);
    run();
  };
  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <button type="button" aria-label={t('sections.options', { name })} aria-haspopup="menu" className="mr-1 grid size-7 shrink-0 place-items-center rounded-md text-muted-foreground transition-colors hover:bg-surface hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring">
          <Ellipsis className="size-4" />
        </button>
      </PopoverTrigger>
      <PopoverContent align="end" role="menu" aria-label={t('sections.options', { name })} className="w-[220px] p-1.5" onCloseAutoFocus={(e) => e.preventDefault()}>
        <button type="button" role="menuitem" className={MENU_ITEM} onClick={pick(onRename)}>
          <PenLine /> {t('sections.rename')}
        </button>
        <button type="button" role="menuitem" className={MENU_ITEM} disabled={first} onClick={pick(() => onMove(-1))}>
          <ArrowLeft /> {t('sections.moveBefore')}
        </button>
        <button type="button" role="menuitem" className={MENU_ITEM} disabled={last} onClick={pick(() => onMove(1))}>
          <ArrowRight /> {t('sections.moveAfter')}
        </button>
        <button type="button" role="menuitem" className={cn(MENU_ITEM, 'text-destructive [&_svg]:text-destructive')} onClick={pick(onRemove)}>
          <Trash2 /> {t('sections.remove')}
        </button>
      </PopoverContent>
    </Popover>
  );
}
