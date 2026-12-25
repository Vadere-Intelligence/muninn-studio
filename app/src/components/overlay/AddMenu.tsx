import { ImagePlus, LayoutGrid, Library, Map as MapIcon, Mic, Music2, PictureInPicture2, Plus, ScanFace, Snowflake, SquareStack, Sticker, Type } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Tip } from '@/components/ui/tooltip';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';

export type AddKind = 'media' | 'music' | 'library' | 'voice' | 'map' | 'text' | 'photo' | 'sticker' | 'collage' | 'blur' | 'particles' | 'section';

interface AddItem {
  kind: AddKind;
  title: string;
  hint: string;
  icon: React.ReactNode;
}

/** Everything that can be added, in two groups: new scenes and sound for the film, and things laid over a scene. */
function groups(t: ReturnType<typeof useT>['t']): { title: string; items: AddItem[] }[] {
  return [
  {
    title: t('overlay.add.group.film'),
    items: [
      { kind: 'media', title: t('overlay.add.media.title'), hint: t('overlay.add.media.hint'), icon: <ImagePlus /> },
      { kind: 'music', title: t('overlay.add.music.title'), hint: t('overlay.add.music.hint'), icon: <Music2 /> },
      { kind: 'library', title: t('overlay.add.library.title'), hint: t('overlay.add.library.hint'), icon: <Library /> },
      { kind: 'voice', title: t('overlay.add.voice.title'), hint: t('overlay.add.voice.hint'), icon: <Mic /> },
      { kind: 'map', title: t('overlay.add.map.title'), hint: t('overlay.add.map.hint'), icon: <MapIcon /> },
      { kind: 'section', title: t('sections.add'), hint: t('sections.addHint'), icon: <SquareStack /> },
    ],
  },
  {
    title: t('overlay.add.group.overlay'),
    items: [
      { kind: 'text', title: t('overlay.add.text.title'), hint: t('overlay.add.text.hint'), icon: <Type /> },
      { kind: 'photo', title: t('overlay.add.photo.title'), hint: t('overlay.add.photo.hint'), icon: <PictureInPicture2 /> },
      { kind: 'sticker', title: t('overlay.add.sticker.title'), hint: t('overlay.add.sticker.hint'), icon: <Sticker /> },
      { kind: 'collage', title: t('overlay.add.collage.title'), hint: t('overlay.add.collage.hint'), icon: <LayoutGrid /> },
      { kind: 'particles', title: t('overlay.add.particles.title'), hint: t('overlay.add.particles.hint'), icon: <Snowflake /> },
      { kind: 'blur', title: t('overlay.add.blur.title'), hint: t('overlay.add.blur.hint'), icon: <ScanFace /> },
    ],
  },
  ];
}

/** "Añadir" in the editor's header: the one place to add anything to the film, each entry with one line of explanation. */
export function AddMenu({ active, onPick, compact = false, tight = false }: { active: AddKind | null; onPick: (kind: AddKind) => void; compact?: boolean; tight?: boolean }): React.JSX.Element {
  const { t } = useT();
  const [open, setOpen] = useState(false);
  return (
    <Popover open={open} onOpenChange={setOpen}>
      <Tip label={t('overlay.add.tooltip')}>
        <PopoverTrigger asChild>
          <Button variant="outline" size={compact ? 'icon' : 'default'} aria-label={t('overlay.add.button')} aria-haspopup="menu" aria-expanded={open} className={cn(tight && !compact && 'px-3', active && 'border-accent text-accent-text')}>
            <Plus /> {compact ? null : t('overlay.add.button')}
          </Button>
        </PopoverTrigger>
      </Tip>
      <PopoverContent
        align="end"
        className="max-h-[calc(100vh-96px)] w-[340px] overflow-y-auto p-2"
        role="menu"
        aria-label={t('overlay.add.menu')}
        // Closing hands the focus back to the button, which would open its tooltip again over the preview.
        onCloseAutoFocus={(e) => e.preventDefault()}
      >
        {groups(t).map((group, gi) => (
          <div key={group.title} role="group" aria-label={group.title} className={cn(gi > 0 && 'mt-1 border-t border-border pt-1')}>
            <p className="px-3 pb-1 pt-2 text-xs font-medium text-muted-foreground">{group.title}</p>
            {group.items.map((item) => (
              <button
                key={item.kind}
                type="button"
                role="menuitem"
                onClick={() => {
                  setOpen(false);
                  onPick(item.kind);
                }}
                className="group flex w-full items-center gap-3 rounded-lg px-3 py-1 text-left transition-colors hover:bg-raised focus-visible:bg-raised"
              >
                <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-raised text-accent-text transition-colors group-hover:bg-accent group-hover:text-accent-foreground [&_svg]:size-4">{item.icon}</span>
                <span className="min-w-0">
                  <span className="block text-sm font-medium">{item.title}</span>
                  <span className="block text-xs leading-snug text-muted-foreground">{item.hint}</span>
                </span>
              </button>
            ))}
          </div>
        ))}
      </PopoverContent>
    </Popover>
  );
}
