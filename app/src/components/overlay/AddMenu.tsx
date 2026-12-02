import { ImagePlus, LayoutGrid, Library, Map as MapIcon, Mic, Music2, PictureInPicture2, Plus, ScanFace, Snowflake, Sticker, Type } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Tip } from '@/components/ui/tooltip';
import { cn } from '@/lib/utils';

export type AddKind = 'media' | 'music' | 'library' | 'voice' | 'map' | 'text' | 'photo' | 'sticker' | 'collage' | 'blur' | 'particles';

interface AddItem {
  kind: AddKind;
  title: string;
  hint: string;
  icon: React.ReactNode;
}

/** Everything that can be added, in two groups: new scenes and sound for the film, and things laid over a scene. */
const GROUPS: { title: string; items: AddItem[] }[] = [
  {
    title: 'A la película',
    items: [
      { kind: 'media', title: 'Fotos y vídeos', hint: 'Elige los de tu ordenador', icon: <ImagePlus /> },
      { kind: 'music', title: 'Mis canciones', hint: 'Elige canciones de tu ordenador', icon: <Music2 /> },
      { kind: 'library', title: 'Música de Muninn', hint: 'Temas y sonidos libres de derechos', icon: <Library /> },
      { kind: 'voice', title: 'Voz o sonido', hint: 'Graba tu voz o pon un sonido', icon: <Mic /> },
      { kind: 'map', title: 'Mapa del viaje', hint: 'Una escena con el recorrido', icon: <MapIcon /> },
    ],
  },
  {
    title: 'Sobre la imagen',
    items: [
      { kind: 'text', title: 'Texto', hint: 'Un título, un rótulo o los créditos', icon: <Type /> },
      { kind: 'photo', title: 'Foto o vídeo encima', hint: 'Una imagen pequeña sobre la escena', icon: <PictureInPicture2 /> },
      { kind: 'sticker', title: 'Pegatina', hint: 'Flechas, corazones, marcos…', icon: <Sticker /> },
      { kind: 'collage', title: 'Collage', hint: 'Varias fotos juntas en una escena', icon: <LayoutGrid /> },
      { kind: 'particles', title: 'Partículas', hint: 'Nieve, lluvia, confeti, chispas, burbujas…', icon: <Snowflake /> },
      { kind: 'blur', title: 'Difuminar una cara o zona', hint: 'Tapa una cara, una matrícula o una pantalla', icon: <ScanFace /> },
    ],
  },
];

/** "Añadir" in the editor's header: the one place to add anything to the film, each entry with one line of explanation. */
export function AddMenu({ active, onPick, compact = false }: { active: AddKind | null; onPick: (kind: AddKind) => void; compact?: boolean }): React.JSX.Element {
  const [open, setOpen] = useState(false);
  return (
    <Popover open={open} onOpenChange={setOpen}>
      <Tip label="Añadir fotos, música, voz, mapa, texto y más">
        <PopoverTrigger asChild>
          <Button variant="outline" size={compact ? 'icon' : 'default'} aria-label="Añadir" aria-haspopup="menu" aria-expanded={open} className={cn(active && 'border-accent text-accent-text')}>
            <Plus /> {compact ? null : 'Añadir'}
          </Button>
        </PopoverTrigger>
      </Tip>
      <PopoverContent
        align="end"
        className="max-h-[calc(100vh-96px)] w-[340px] overflow-y-auto p-2"
        role="menu"
        aria-label="Añadir a la película"
        // Closing hands the focus back to the button, which would open its tooltip again over the preview.
        onCloseAutoFocus={(e) => e.preventDefault()}
      >
        {GROUPS.map((group, gi) => (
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
