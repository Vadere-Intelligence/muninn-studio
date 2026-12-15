import { Star, User } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { useT } from '@/lib/i18n';
import { faceCrop } from '@/lib/library';
import { thumbnail, thumbnailNow } from '@/lib/media';
import { fileUrl } from '@/lib/rpc';
import { cn } from '@/lib/utils';

/** The cached thumbnail of a photo or video as a loadable URL (null while it is being made). */
export function useThumb(path: string | null, size = 360): string | null {
  const [loaded, setLoaded] = useState<{ path: string; size: number; file: string } | null>(null);
  const known = path ? (loaded?.path === path && loaded.size === size ? loaded.file : thumbnailNow(path, size)) : null;
  useEffect(() => {
    if (!path || known) {
      return;
    }
    let alive = true;
    thumbnail(path, size)
      .then((file) => alive && setLoaded({ path, size, file }))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [path, size, known]);
  return known ? fileUrl(known) : null;
}

/** Five stars. Pressing the star that is already lit takes the rating off. */
export function Stars({ value, onChange, size = 'md', label }: { value: number; onChange?: (v: number) => void; size?: 'sm' | 'md'; label?: string }): React.JSX.Element {
  const { t } = useT();
  const px = size === 'sm' ? 'size-3.5' : 'size-5';
  if (!onChange) {
    // only shown: a photo cell is a button itself, and buttons inside a button are five more nodes for each cell and not valid
    return (
      <span role="img" aria-label={label ?? t('library.stars.n', { count: value })} className="inline-flex items-center gap-0.5">
        {[1, 2, 3, 4, 5].map((n) => (
          <Star key={n} aria-hidden="true" className={cn(px, 'm-0.5', value >= n ? 'fill-current text-accent' : 'text-muted-foreground/60')} />
        ))}
      </span>
    );
  }
  return (
    <div role="group" aria-label={label ?? t('library.stars.label')} className="inline-flex items-center gap-0.5">
      {[1, 2, 3, 4, 5].map((n) => (
        <button
          key={n}
          type="button"
          aria-label={t('library.stars.n', { count: n })}
          aria-pressed={value >= n}
          onClick={() => onChange(value === n ? 0 : n)}
          className={cn('grid place-items-center rounded-md p-0.5 transition-transform hover:scale-110', value >= n ? 'text-accent' : 'text-muted-foreground/60 hover:text-accent')}
        >
          <Star className={cn(px, value >= n && 'fill-current')} />
        </button>
      ))}
    </div>
  );
}

/** The face of a person, cut out of one of their photos with CSS (no extra files). The picture's own shape is read once it has loaded. */
export function FaceAvatar({ path, box, size = 44, className }: { path: string | null; box: { x: number; y: number; w: number; h: number } | null; size?: number; className?: string }): React.JSX.Element {
  const url = useThumb(path, 480);
  const [natural, setNatural] = useState<{ w: number; h: number } | null>(null);
  useEffect(() => setNatural(null), [url]);
  const crop = box && natural ? faceCrop(box, natural.w, natural.h, size) : null;
  return (
    <span className={cn('relative grid shrink-0 place-items-center overflow-hidden rounded-full bg-raised text-muted-foreground', className)} style={{ width: size, height: size }} aria-hidden="true">
      {url && box ? (
        <img
          src={url}
          alt=""
          draggable={false}
          onLoad={(e) => setNatural({ w: e.currentTarget.naturalWidth, h: e.currentTarget.naturalHeight })}
          className={cn('absolute max-w-none transition-opacity', crop ? 'opacity-100' : 'opacity-0')}
          style={crop ? { width: crop.width, height: crop.height, left: crop.left, top: crop.top } : { width: size, height: size }}
        />
      ) : (
        <User className="size-1/2" />
      )}
    </span>
  );
}
