import { Clapperboard, X } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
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
        <span className="mt-1.5 line-clamp-2 min-h-[2.5rem] break-words px-0.5 text-sm font-medium leading-5">{project.name}</span>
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
