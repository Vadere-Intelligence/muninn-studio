import { Minus, Plus } from 'lucide-react';
import * as React from 'react';
import { useSyncExternalStore } from 'react';
import type { ZoomPan } from '@/components/photo/useZoomPan';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';
import { zoomPercent } from '@/lib/zoomPan';

const ZOOM_STEP = 1.25;

/** «− 250 % + · Ajustar · 100 %»: the zoom buttons over a picture that zooms and pans (big photo editor, «Borrar objetos»). */
export function ZoomBar({ zoom, className }: { zoom: Pick<ZoomPan, 'store' | 'fit' | 'oneToOne' | 'oneToOneAt' | 'zoomBy'> & Partial<Pick<ZoomPan, 'sharpestAt'>>; className?: string }): React.JSX.Element {
  const { t } = useT();
  const { view } = useSyncExternalStore(zoom.store.subscribe, zoom.store.get);
  const percent = zoomPercent(view.scale, zoom.oneToOneAt);
  // the button says how far it really goes when the picture drawn cannot show every pixel of the photo (R2-7)
  const sharpest = zoom.sharpestAt !== undefined ? zoomPercent(zoom.sharpestAt, zoom.oneToOneAt) : 100;
  const btn = 'grid h-8 min-w-8 place-items-center rounded-md px-2 text-xs font-medium text-white hover:bg-white/15 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent';
  return (
    <div className={cn('z-20 flex items-center gap-0.5 rounded-lg bg-black/65 p-1 text-white shadow-lg backdrop-blur-md', className)} data-testid="zoom-bar" onPointerDown={(e) => e.stopPropagation()} onDoubleClick={(e) => e.stopPropagation()}>
      <button type="button" className={btn} onClick={() => zoom.zoomBy(1 / ZOOM_STEP)} aria-label={t('editor.photo.zoomOut')}>
        <Minus className="size-4" />
      </button>
      <span className="w-14 text-center text-xs tabular" aria-live="polite" aria-label={t('editor.photo.zoom', { percent })} data-testid="zoom-percent">
        {percent} %
      </span>
      <button type="button" className={btn} onClick={() => zoom.zoomBy(ZOOM_STEP)} aria-label={t('editor.photo.zoomIn')}>
        <Plus className="size-4" />
      </button>
      <span className="mx-1 h-5 w-px bg-white/25" aria-hidden="true" />
      <button type="button" className={btn} onClick={zoom.fit} data-testid="zoom-fit">
        {t('editor.photo.fit')}
      </button>
      <button type="button" className={btn} onClick={zoom.oneToOne} data-testid="zoom-100" title={sharpest < 100 ? t('editor.photo.sharpestHint') : undefined}>
        {sharpest < 100 ? t('editor.photo.sharpest', { percent: sharpest }) : t('editor.photo.oneToOne')}
      </button>
    </div>
  );
}
