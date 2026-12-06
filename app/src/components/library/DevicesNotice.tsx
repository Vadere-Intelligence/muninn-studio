import { ChevronRight, Smartphone } from 'lucide-react';
import * as React from 'react';
import { Tip } from '@/components/ui/tooltip';
import { noticeState, type DeviceSummary } from '@/lib/devices';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';

/**
 * The quiet line of the library when what it shows comes from several phones: «Fotos de 3 móviles: horas alineadas». It opens the review of the clocks.
 */
export function DevicesNotice({ devices, onOpen }: { devices: DeviceSummary[]; onOpen: () => void }): React.JSX.Element {
  const { t } = useT();
  const { state, pending } = noticeState(devices);
  const text =
    state === 'aligned'
      ? t('devices.notice.aligned', { count: devices.length })
      : state === 'partial'
        ? t('devices.notice.partial', { count: devices.length, pending })
        : t('devices.notice.review', { count: devices.length });
  return (
    <Tip label={t('devices.notice.tip')}>
      <button
        type="button"
        data-testid="devices-notice"
        data-state={state}
        onClick={onOpen}
        className={cn(
          'inline-flex h-8 items-center gap-1.5 rounded-full border px-3 text-sm transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent',
          state === 'aligned' ? 'border-border bg-transparent text-muted-foreground hover:bg-raised hover:text-foreground' : 'border-accent/40 bg-accent/10 text-accent-text hover:bg-accent/20',
        )}
      >
        <Smartphone className="size-3.5" />
        {text}
        <ChevronRight className="size-3.5 opacity-70" />
      </button>
    </Tip>
  );
}
