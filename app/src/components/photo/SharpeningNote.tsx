import * as React from 'react';
import { Spinner } from '@/components/ui/spinner';
import { useT } from '@/lib/i18n';
import { useSlow } from '@/lib/slow';
import { cn } from '@/lib/utils';

/** «Afinando la foto…»: the photo on screen is the reduced one and its own pixels are on their way (only said when it lasts). */
export function SharpeningNote({ active, className }: { active: boolean; className?: string }): React.JSX.Element | null {
  const { t } = useT();
  return useSlow(active) ? (
    <span role="status" data-testid="photo-sharpening" className={cn('pointer-events-none z-20 flex items-center gap-1.5 rounded-full bg-black/65 px-2.5 py-1 text-[11px] text-white', className)}>
      <Spinner className="size-3" /> {t('editor.photo.sharpening')}
    </span>
  ) : null;
}
