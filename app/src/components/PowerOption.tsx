import * as React from 'react';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { useJobs } from '@/lib/jobs';

/** «Apagar el ordenador al terminar» with the choice between shutting down and suspending. One choice for everything that is running, queue included. */
export function PowerOption({ className }: { className?: string }): React.JSX.Element {
  const { power, setPower } = useJobs();
  const on = power !== 'none';
  return (
    <div className={className} data-testid="power-option">
      <div className="flex min-h-10 items-center justify-between gap-4">
        <label htmlFor="power-switch" className="min-w-0 cursor-pointer">
          <span className="block text-sm font-medium">Apagar el ordenador al terminar</span>
          <span className="block text-xs text-muted-foreground">Solo si todo sale bien. Antes te avisa y puedes cancelarlo.</span>
        </label>
        <Switch id="power-switch" checked={on} onCheckedChange={(v) => setPower(v ? 'shutdown' : 'none')} />
      </div>
      {on ? (
        <Segmented<'shutdown' | 'suspend'> label="Qué hacer al terminar" className="mt-2" value={power === 'suspend' ? 'suspend' : 'shutdown'} onChange={setPower} options={[{ value: 'shutdown', label: 'Apagar' }, { value: 'suspend', label: 'Suspender' }]} />
      ) : null}
    </div>
  );
}
