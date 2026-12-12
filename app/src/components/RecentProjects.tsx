import { Clapperboard, X } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Tip } from '@/components/ui/tooltip';
import { clock, timeAgo } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { cn } from '@/lib/utils';
import type { RecentProject } from '@shared/api';

/** A saved film as a small poster: its cover, its name on two lines, how long it is and when it was last opened. */
export function RecentCard({ project, onOpen, onForget, className }: { project: RecentProject; onOpen: (path: string) => void; onForget: (path: string) => void; className?: string }): React.JSX.Element {
  const { t } = useT();
  const [broken, setBroken] = useState(false);
  const meta = [project.seconds ? clock(project.seconds) : null, timeAgo(project.openedAt)].filter(Boolean).join(' · ');
  return (
    <div className={cn('group relative min-w-0', className)}>
      <button
        type="button"
        onClick={() => onOpen(project.path)}
        title={project.path}
        className="block w-full rounded-xl p-1.5 text-left outline-none transition-colors hover:bg-raised focus-visible:ring-2 focus-visible:ring-accent"
      >
        <span className="relative grid aspect-video w-full place-items-center overflow-hidden rounded-lg bg-raised">
          {project.cover && !broken ? (
            <img src={fileUrl(project.cover)} alt="" className="size-full object-cover" onError={() => setBroken(true)} />
          ) : (
            <Clapperboard className="size-6 text-muted-foreground" aria-hidden="true" />
          )}
        </span>
        <span className="mt-1.5 line-clamp-2 break-words px-0.5 text-sm font-medium leading-5">{project.name}</span>
        <span className="block truncate px-0.5 text-xs text-muted-foreground">{meta}</span>
      </button>
      <button
        type="button"
        aria-label={t('misc.recent.forget', { name: project.name })}
        onClick={() => onForget(project.path)}
        className="absolute right-2.5 top-2.5 grid size-8 place-items-center rounded-md bg-black/55 text-white opacity-0 backdrop-blur transition-opacity hover:bg-black/75 focus-visible:opacity-100 group-hover:opacity-100 motion-reduce:transition-none"
      >
        <X className="size-4" />
      </button>
    </div>
  );
}

/**
 * The last film, on the start screen at every window size: «Seguir con «Vacaciones» · 3:00 · hace 5 minutos» with «Abrir», and «Ver todas»
 * for the other recent films (each one can be opened or forgotten there).
 */
export function ContinueCard({ recent, onOpen, onForget, className }: { recent: RecentProject[]; onOpen: (path: string) => void; onForget: (path: string) => void; className?: string }): React.JSX.Element | null {
  const { t } = useT();
  const [broken, setBroken] = useState(false);
  const last = recent[0];
  if (!last) {
    return null;
  }
  const meta = [last.seconds ? clock(last.seconds) : null, timeAgo(last.openedAt)].filter(Boolean).join(' · ');
  return (
    <section aria-label={t('start.recent.continueLabel')} data-testid="continue-card" className={cn('flex min-w-0 items-center gap-3 rounded-xl border border-border bg-surface p-2 pr-3', className)}>
      <button type="button" onClick={() => onOpen(last.path)} title={last.path} tabIndex={-1} aria-hidden="true" className="grid aspect-video w-[88px] shrink-0 place-items-center overflow-hidden rounded-lg bg-raised">
        {last.cover && !broken ? <img src={fileUrl(last.cover)} alt="" className="size-full object-cover" onError={() => setBroken(true)} /> : <Clapperboard className="size-5 text-muted-foreground" />}
      </button>
      <div className="min-w-0 flex-1">
        <p className="truncate text-sm font-medium">{t('start.recent.continue', { name: last.name })}</p>
        <p className="truncate text-xs text-muted-foreground">{meta}</p>
      </div>
      <Button variant="secondary" className="shrink-0" onClick={() => onOpen(last.path)}>
        {t('start.recent.open')}
      </Button>
      {recent.length > 1 ? (
        <Popover>
          <PopoverTrigger asChild>
            <Button variant="ghost" className="shrink-0 px-3">
              {t('start.recent.seeAll')}
            </Button>
          </PopoverTrigger>
          <PopoverContent align="end" className="max-h-[var(--radix-popover-content-available-height)] w-[min(600px,calc(100vw-64px))] overflow-y-auto p-3" aria-label={t('start.recent.navLabel')}>
            <div className="grid grid-cols-3 gap-2">
              {recent.slice(0, 9).map((r) => (
                <RecentCard key={r.path} project={r} onOpen={onOpen} onForget={onForget} />
              ))}
            </div>
          </PopoverContent>
        </Popover>
      ) : (
        <Tip label={t('misc.recent.forget', { name: last.name })}>
          <Button variant="ghost" size="icon" className="shrink-0" aria-label={t('misc.recent.forget', { name: last.name })} onClick={() => onForget(last.path)}>
            <X />
          </Button>
        </Tip>
      )}
    </section>
  );
}
