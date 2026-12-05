import * as React from 'react';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { useT } from '@/lib/i18n';
import { useJobs } from '@/lib/jobs';

/** «Apagar el ordenador al terminar» with the choice between shutting down and suspending. One choice for everything that is running, queue included. */
export function PowerOption({ className }: { className?: string }): React.JSX.Element {
  const { t } = useT();
  const { power, setPower } = useJobs();
  const on = power !== 'none';
  return (
    <div className={className} data-testid="power-option">
      <div className="flex min-h-10 items-center justify-between gap-4">
        <label htmlFor="power-switch" className="min-w-0 cursor-pointer">
          <span className="block text-sm font-medium">{t('export.power.option.title')}</span>
          <span className="block text-xs text-muted-foreground">{t('export.power.option.description')}</span>
        </label>
        <Switch id="power-switch" checked={on} onCheckedChange={(v) => setPower(v ? 'shutdown' : 'none')} />
      </div>
      {on ? (
        <Segmented<'shutdown' | 'suspend'> label={t('export.power.option.whatToDo')} className="mt-2" value={power === 'suspend' ? 'suspend' : 'shutdown'} onChange={setPower} options={[{ value: 'shutdown', label: t('export.power.option.shutdown') }, { value: 'suspend', label: t('export.power.option.suspend') }]} />
      ) : null}
    </div>
  );
}
