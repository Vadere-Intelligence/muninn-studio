import { LayoutGrid, PictureInPicture2, Plus, ScanFace, Snowflake, Sticker, Type } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Tip } from '@/components/ui/tooltip';
import { cn } from '@/lib/utils';

export type AddKind = 'text' | 'photo' | 'sticker' | 'collage' | 'blur' | 'particles';

const ITEMS: { kind: AddKind; title: string; hint: string; icon: React.ReactNode }[] = [
  { kind: 'text', title: 'Texto', hint: 'Un título, un rótulo o los créditos', icon: <Type /> },
  { kind: 'photo', title: 'Foto o vídeo encima', hint: 'Una imagen pequeña sobre la escena', icon: <PictureInPicture2 /> },
  { kind: 'sticker', title: 'Pegatina', hint: 'Flechas, corazones, marcos…', icon: <Sticker /> },
  { kind: 'collage', title: 'Collage', hint: 'Varias fotos juntas en una escena', icon: <LayoutGrid /> },
  { kind: 'particles', title: 'Partículas', hint: 'Nieve, lluvia, confeti, chispas, burbujas…', icon: <Snowflake /> },
  { kind: 'blur', title: 'Difuminar una cara o zona', hint: 'Tapa una cara, una matrícula o una pantalla', icon: <ScanFace /> },
];

/** "Añadir" in the editor's header: the four things that can go on top of the film, each with one line of explanation. */
export function AddMenu({ active, onPick }: { active: AddKind | null; onPick: (kind: AddKind) => void }): React.JSX.Element {
  const [open, setOpen] = useState(false);
  return (
    <Popover open={open} onOpenChange={setOpen}>
      <Tip label="Añadir texto, fotos encima, pegatinas, un collage o un difuminado">
        <PopoverTrigger asChild>
          <Button variant="outline" aria-haspopup="menu" aria-expanded={open} className={cn(active && 'border-accent text-accent-text')}>
            <Plus /> Añadir
          </Button>
        </PopoverTrigger>
      </Tip>
      <PopoverContent align="end" className="w-[300px] p-2" role="menu" aria-label="Añadir a la película">
        {ITEMS.map((item) => (
          <button
            key={item.kind}
            type="button"
            role="menuitem"
            onClick={() => {
              setOpen(false);
              onPick(item.kind);
            }}
            className="group flex w-full items-center gap-3 rounded-lg px-3 py-2.5 text-left transition-colors hover:bg-raised focus-visible:bg-raised"
          >
            <span className="grid size-10 shrink-0 place-items-center rounded-lg bg-raised text-accent-text transition-colors group-hover:bg-accent group-hover:text-accent-foreground [&_svg]:size-5">{item.icon}</span>
            <span className="min-w-0">
              <span className="block text-sm font-medium">{item.title}</span>
              <span className="block truncate text-xs text-muted-foreground">{item.hint}</span>
            </span>
          </button>
        ))}
      </PopoverContent>
    </Popover>
  );
}
