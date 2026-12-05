import { CheckCircle2, Disc3, ListPlus, Loader2, RefreshCw, TriangleAlert } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { PowerOption } from '@/components/PowerOption';
import { gigabytes, mediaProblem, type Drive } from '@/lib/burn';
import { timeText } from '@/lib/estimate';
import { burnInput } from '@/lib/exportEstimate';
import { t, useT } from '@/lib/i18n';
import { useJobs } from '@/lib/jobs';
import { elapsedText, PanelShell, remainingText } from '@/components/ExportShell';
import { baseName, clock } from '@/lib/format';
import { friendlyError } from '@/lib/errors';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent } from '@/lib/types';
import { cn } from '@/lib/utils';

interface Devices {
  tool?: string | null;
  installHint?: string | null;
  dryRun: boolean;
  drives: Drive[];
}

type SpeedChoice = '0' | '2' | '4' | '6';

type Phase = { name: 'config' } | { name: 'running'; stage: 'burning' | 'verifying'; fraction: number; started: number } | { name: 'done'; seconds: number; verified: boolean; dryRun: boolean } | { name: 'error'; message: string };

function gb(bytes: number): string {
  return gigabytes(bytes);
}

/** Burns the ISO that was just made onto a Blu-ray, with a media check, a speed choice, progress and a read-back check. */
export function BurnPanel({ iso, onClose, onBack, setBusy }: { iso: string; onClose: () => void; onBack: () => void; setBusy: (b: boolean) => void }): React.JSX.Element {
  const { t, f } = useT();
  const jobs = useJobs();
  const [devices, setDevices] = useState<Devices | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const [speed, setSpeed] = useState<SpeedChoice>('0');
  const [isoBytes, setIsoBytes] = useState<number | null>(null);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  const [, tick] = useState(0);
  useEffect(() => {
    if (phase.name !== 'running') {
      return;
    }
    const timer = window.setInterval(() => tick((n) => n + 1), 1000);
    return () => window.clearInterval(timer);
  }, [phase.name]);

  const refresh = useCallback(() => {
    rpc<Devices>('burn.devices', {})
      .promise.then((d) => {
        setDevices(d);
        setFailed(null);
        setSelected((cur) => (cur && d.drives.some((x) => x.path === cur) ? cur : (d.drives[0]?.path ?? null)));
      })
      .catch((e: unknown) => setFailed(errorMessage(e)));
  }, []);
  useEffect(() => {
    refresh();
    // A disc put in or taken out changes what is possible: look again every few seconds while the choice is open.
    const timer = window.setInterval(() => phase.name === 'config' && refresh(), 4000);
    return () => window.clearInterval(timer);
  }, [refresh, phase.name]);
  useEffect(() => {
    void window.muninn.fileSize(iso).then(setIsoBytes).catch(() => setIsoBytes(null));
  }, [iso]);

  const drive = devices?.drives.find((d) => d.path === selected);
  const problem = mediaProblem(drive, isoBytes);
  const mediaText = (m: Drive['media']): string => {
    if (!m) {
      return t('export.burn.media.empty');
    }
    const kind = m.kind ?? t('export.burn.media.defaultKind');
    const media = t(m.blank ? 'export.burn.media.blank' : m.rewritable ? 'export.burn.media.rewritable' : 'export.burn.media.withData', { kind });
    return m.capacityBytes ? t(m.capacityIsNominal ? 'export.burn.media.capacityApprox' : 'export.burn.media.capacity', { media, size: gb(m.capacityBytes) }) : media;
  };
  const noTool = devices !== null && !devices.tool && !devices.dryRun;

  const burnTime = isoBytes ? timeText(jobs.estimate(burnInput(isoBytes, Number(speed)))) : null;

  /** Puts the burn in the queue (it burns whatever disc is in that drive when its turn comes). */
  const enqueue = (): void => {
    if (!drive || !isoBytes) {
      return;
    }
    jobs.enqueue({ kind: 'burn', title: t('export.burn.jobTitle'), detail: `${baseName(iso)} · ${drive.name}`, method: 'burn.start', params: { iso, device: drive.path, speed: Number(speed), verify: true }, allow: [], input: burnInput(isoBytes, Number(speed)) });
    toast.success(t('export.burn.addedToQueue'), { action: { label: t('export.burn.viewQueue'), onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (!drive) {
      return;
    }
    if (jobs.running) {
      toast(t('export.burn.queueBusy'), { description: t('export.burn.queueBusyHint') });
      return;
    }
    const started = Date.now();
    setPhase({ name: 'running', stage: 'burning', fraction: 0, started });
    const handle = rpc<{ verified: boolean; dryRun: boolean; seconds: number }>('burn.start', { iso, device: drive.path, speed: Number(speed), verify: true }, (p: ProgressEvent) => {
      if (p.stage === 'burning' || p.stage === 'verifying') {
        setPhase({ name: 'running', stage: p.stage, fraction: p.total > 0 ? p.done / p.total : 0, started });
      }
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      const took = (Date.now() - started) / 1000;
      if (isoBytes && !r.dryRun) {
        jobs.record(burnInput(isoBytes, Number(speed)), took);
      }
      setPhase({ name: 'done', seconds: took, verified: r.verified, dryRun: r.dryRun });
      toast.success(r.dryRun ? t('export.burn.dryRunDone') : t('export.burn.burned'));
      jobs.afterDirect(true);
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'config' });
        toast(t('export.burn.cancelled'));
      } else {
        setPhase({ name: 'error', message: friendlyError(e) });
      }
    }
  };

  if (phase.name === 'running') {
    const burning = phase.stage === 'burning';
    const fraction = burning ? 0.7 * phase.fraction : 0.7 + 0.3 * phase.fraction;
    const elapsed = (Date.now() - phase.started) / 1000;
    const left = remainingText(elapsed, fraction);
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            {t('common.cancel')}
          </Button>
        }
      >
        <div className="space-y-5">
          <ol className="space-y-2" aria-live="polite">
            <li className={cn('flex items-center gap-3 text-sm', burning ? 'font-medium' : 'text-muted-foreground')}>
              {burning ? <span className="breathe size-4 rounded-full border-2 border-accent" /> : <CheckCircle2 className="size-4 text-accent-text" />}
              {t('export.burn.stageBurning')}
              {burning ? <span className="ml-auto text-xs text-muted-foreground tabular">{f.percent(phase.fraction)}</span> : null}
            </li>
            <li className={cn('flex items-center gap-3 text-sm', burning ? 'text-muted-foreground/60' : 'font-medium')}>
              {burning ? <span className="size-4 rounded-full border-2 border-border" /> : <span className="breathe size-4 rounded-full border-2 border-accent" />}
              {t('export.burn.stageVerifying')}
              {!burning ? <span className="ml-auto text-xs text-muted-foreground tabular">{f.percent(phase.fraction)}</span> : null}
            </li>
          </ol>
          <Progress value={fraction} label={t('export.burn.progressLabel')} />
          <p className="text-xs text-muted-foreground tabular">
            {t('export.burn.runningNote', { status: `${left ? `${left} ` : ''}${elapsedText(elapsed)}` })}
          </p>
        </div>
      </PanelShell>
    );
  }

  if (phase.name === 'done') {
    return (
      <PanelShell
        footer={
          <Button variant="primary" onClick={onClose}>
            {t('common.close')}
          </Button>
        }
      >
        <div className="space-y-6">
          <h3 className="font-display text-xl font-semibold tracking-tight">{phase.dryRun ? t('export.burn.doneTitleDryRun') : t('export.burn.doneTitle')}</h3>
          <div className="flex items-start gap-3">
            <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
            <div className="text-sm">
              <p>{phase.dryRun ? t('export.burn.doneDryRun') : phase.verified ? t('export.burn.doneVerified') : t('export.burn.doneUnverified')}</p>
              <p className="text-muted-foreground">{t('export.burn.tookTime', { time: clock(phase.seconds) })}</p>
            </div>
          </div>
        </div>
      </PanelShell>
    );
  }

  if (phase.name === 'error') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={onClose}>
              {t('common.close')}
            </Button>
            <Button variant="secondary" onClick={() => setPhase({ name: 'config' })}>
              {t('export.burn.tryAgain')}
            </Button>
          </>
        }
      >
        <p className="text-sm text-destructive select-text">{t('export.burn.errorFailed', { message: phase.message })}</p>
      </PanelShell>
    );
  }

  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onBack}>
            {t('common.back')}
          </Button>
          <Button variant="secondary" disabled={!drive || !!problem || noTool} onClick={enqueue}>
            <ListPlus /> {t('export.burn.addToQueue')}
          </Button>
          <Button variant="primary" disabled={!drive || !!problem || noTool} onClick={() => void start()}>
            {t('export.burn.burnDisc')}
          </Button>
        </>
      }
    >
    <div className="space-y-5">
      <p className="text-sm text-muted-foreground">{t('export.burn.insertDisc')}</p>

      {failed ? <p className="text-sm text-destructive">{t('export.burn.drivesFailed', { message: failed })}</p> : null}
      {devices === null && !failed ? (
        <p className="flex items-center gap-2 text-sm text-muted-foreground">
          <Loader2 className="size-4 animate-spin" /> {t('export.burn.searching')}
        </p>
      ) : null}

      {noTool ? (
        <div className="space-y-2 rounded-lg border border-border p-3 text-sm">
          <p className="flex items-center gap-2 font-medium">
            <TriangleAlert className="size-4 text-accent-text" /> {t('export.burn.toolMissing')}
          </p>
          <p className="text-muted-foreground">{t('export.burn.toolMissingHint')}</p>
          <code className="block select-text rounded-md bg-raised px-3 py-2 font-mono text-xs">{devices?.installHint}</code>
        </div>
      ) : null}

      {devices && devices.drives.length === 0 ? (
        <div className="rounded-lg border border-border p-3 text-sm">
          <p className="font-medium">{t('export.burn.noDrives')}</p>
          <p className="text-muted-foreground">{t('export.burn.noDrivesHint')}</p>
        </div>
      ) : null}

      {devices && devices.drives.length > 0 ? (
        <div className="space-y-2">
          <div className="text-sm font-medium">{t('export.burn.drive')}</div>
          <ul className="space-y-1.5">
            {devices.drives.map((d) => {
              const on = d.path === selected;
              return (
                <li key={d.path}>
                  <button type="button" aria-pressed={on} onClick={() => setSelected(d.path)} className={cn('flex w-full items-center gap-3 rounded-lg bg-raised px-3 py-2.5 text-left', on && 'shadow-[0_0_0_1.5px_var(--accent)]')}>
                    <Disc3 className={cn('size-5 shrink-0', on ? 'text-accent-text' : 'text-muted-foreground')} />
                    <span className="min-w-0 flex-1">
                      <span className="block truncate text-sm font-medium">{d.name}</span>
                      <span className="block text-xs text-muted-foreground">{mediaText(d.media)}</span>
                    </span>
                  </button>
                </li>
              );
            })}
          </ul>
          <Button variant="ghost" onClick={refresh}>
            <RefreshCw /> {t('export.burn.lookAgain')}
          </Button>
        </div>
      ) : null}

      {drive ? (
        <div className={cn('rounded-lg border px-3 py-2.5 text-sm', problem ? 'border-destructive/50' : 'border-border')} aria-live="polite">
          {problem ? (
            <p>{problem}</p>
          ) : (
            <p>
              {t('export.burn.imageFits', { size: isoBytes ? gb(isoBytes) : '…' })}
              {burnTime ? <span className="text-muted-foreground" data-testid="burn-time"> {burnTime}.</span> : null}
            </p>
          )}
        </div>
      ) : null}

      <div className="space-y-2">
        <div className="text-sm font-medium">{t('export.burn.speed')}</div>
        <Segmented<SpeedChoice> label={t('export.burn.speedLabel')} value={speed} onChange={setSpeed} options={[{ value: '0', label: t('export.burn.speedAuto') }, { value: '2', label: '2×' }, { value: '4', label: '4×' }, { value: '6', label: '6×' }]} />
        <p className="text-xs text-muted-foreground">{t('export.burn.speedHint')}</p>
      </div>

      {devices?.dryRun ? <p className="text-xs text-accent-text">{t('export.burn.dryRunNote')}</p> : null}
      <PowerOption className="border-t border-border pt-4" />

    </div>
    </PanelShell>
  );
}
