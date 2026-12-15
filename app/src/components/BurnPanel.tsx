import { CheckCircle2, Circle, Disc3, FolderOpen, ListPlus, Printer, RefreshCw, TriangleAlert } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Spinner } from '@/components/ui/spinner';
import { PowerOption } from '@/components/PowerOption';
import { gigabytes, mediaProblem, type DiscImageKind, type Drive } from '@/lib/burn';
import { timeText } from '@/lib/estimate';
import { burnInput } from '@/lib/exportEstimate';
import { t, useT } from '@/lib/i18n';
import { useJobs } from '@/lib/jobs';
import { durationWords, PanelShell, RunningPanel, sizeLabel } from '@/components/ExportShell';
import { baseName } from '@/lib/format';
import { friendlyError } from '@/lib/errors';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent } from '@/lib/types';
import { useSlow } from '@/lib/slow';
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

/**
 * Burns the disc copy that was just made (or one made earlier) onto a blank disc of the right kind, with a media check, a speed choice,
 * progress and a read-back check. At the end it offers another copy and the cover.
 */
export function BurnPanel({ iso, kind, format, onClose, onBack, setBusy, onDone, onCovers }: { iso: string; /** Which blank disc the copy needs. */ kind: DiscImageKind; /** The disc format as the server names it (`bd`, `uhd`, `dvd`, `avchd`); without it the server reads it from the copy. */ format?: string; onClose: () => void; onBack: () => void; setBusy: (b: boolean) => void; /** Told when the burn ends well (whether it was a simulation) and, with null, when another copy is started. */ onDone?: (result: { dryRun: boolean } | null) => void; /** Opens the covers on top of this screen. */ onCovers?: () => void }): React.JSX.Element {
  const { t, f } = useT();
  const jobs = useJobs();
  const [devices, setDevices] = useState<Devices | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  /** The person asked to look again (the look every four seconds says nothing). */
  const [looking, setLooking] = useState(false);
  const slowLook = useSlow(looking);
  const [selected, setSelected] = useState<string | null>(null);
  const [speed, setSpeed] = useState<SpeedChoice>('0');
  const [isoBytes, setIsoBytes] = useState<number | null>(null);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);

  const refresh = useCallback(() => {
    return rpc<Devices>('burn.devices', {})
      .promise.then((d) => {
        setDevices(d);
        setFailed(null);
        setSelected((cur) => (cur && d.drives.some((x) => x.path === cur) ? cur : (d.drives[0]?.path ?? null)));
      })
      .catch((e: unknown) => setFailed(errorMessage(e)));
  }, []);
  useEffect(() => {
    void refresh();
    // A disc put in or taken out changes what is possible: look again every few seconds while the choice is open.
    const timer = window.setInterval(() => {
      if (phase.name === 'config') {
        void refresh();
      }
    }, 4000);
    return () => window.clearInterval(timer);
  }, [refresh, phase.name]);
  useEffect(() => {
    void window.muninn.fileSize(iso).then(setIsoBytes).catch(() => setIsoBytes(null));
  }, [iso]);

  const drive = devices?.drives.find((d) => d.path === selected);
  const problem = mediaProblem(drive, isoBytes, kind);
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
    jobs.enqueue({ kind: 'burn', title: t('export.burn.jobTitle'), detail: `${baseName(iso)} · ${drive.name}`, method: 'burn.start', params: { iso, device: drive.path, speed: Number(speed), verify: true, format }, allow: [], input: burnInput(isoBytes, Number(speed)) });
    toast.success(t('export.burn.addedToQueue'), { action: { label: t('export.burn.viewQueue'), onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (!drive) {
      return;
    }
    if (jobs.running) {
      toast(t('export.burn.queueBusy'), { description: t('export.burn.queueBusyHint'), action: { label: t('export.mp4.queueBusyAction'), onClick: enqueue } });
      return;
    }
    const started = Date.now();
    setPhase({ name: 'running', stage: 'burning', fraction: 0, started });
    const handle = rpc<{ verified: boolean; dryRun: boolean; seconds: number }>('burn.start', { iso, device: drive.path, speed: Number(speed), verify: true, format }, (p: ProgressEvent) => {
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
      onDone?.({ dryRun: r.dryRun });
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
    return (
      <RunningPanel title={burning ? t('export.burn.stageBurning') : t('export.burn.stageVerifying')} fraction={fraction} started={phase.started} note={t('export.burn.runningNote')} onCancel={() => call.current?.cancel()} what="burn">
        <ol className="space-y-2">
          <li className={cn('flex items-center gap-3 text-sm', burning ? 'font-medium' : 'text-muted-foreground')}>
            {burning ? <span className="breathe size-4 rounded-full border-2 border-accent" /> : <CheckCircle2 className="size-4 text-accent-text" />}
            {t('export.burn.stageBurning')}
          </li>
          <li className={cn('flex items-center gap-3 text-sm', burning ? 'text-muted-foreground' : 'font-medium')}>
            {burning ? <Circle className="size-4 text-muted-foreground" aria-hidden /> : <span className="breathe size-4 rounded-full border-2 border-accent" />}
            {t('export.burn.stageVerifying')}
          </li>
        </ol>
      </RunningPanel>
    );
  }

  if (phase.name === 'done') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={onClose}>
              {t('common.close')}
            </Button>
            {onCovers ? (
              <Button variant="secondary" onClick={onCovers}>
                <Printer /> {t('export.burn.makeCover')}
              </Button>
            ) : null}
            <Button
              variant="primary"
              onClick={() => {
                setPhase({ name: 'config' });
                onDone?.(null);
              }}
            >
              <Disc3 /> {t('export.burn.anotherCopy')}
            </Button>
          </>
        }
      >
        <div className="space-y-6">
          <div className="flex items-start gap-3">
            <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
            <div className="space-y-1 text-sm">
              {phase.dryRun ? <p>{t('export.burn.doneDryRun')}</p> : <p>{t('export.burn.doneTryIt')}</p>}
              {!phase.dryRun ? <p className="text-muted-foreground">{phase.verified ? t('export.burn.doneVerified') : t('export.burn.doneUnverified')}</p> : null}
              <p className="text-muted-foreground">{t('export.burn.tookTime', { time: durationWords(phase.seconds) })}</p>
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
      <p className="text-sm text-muted-foreground">{kind === 'bluray' ? t('export.burn.insertDisc') : kind === 'dvd' ? t('export.burn.insertDiscDvd') : t('export.burn.insertDiscAny')}</p>

      {failed ? <p className="text-sm text-destructive">{t('export.burn.drivesFailed', { message: failed })}</p> : null}
      {devices === null && !failed ? (
        <p role="status" className="flex items-center gap-2 text-sm text-muted-foreground">
          <Spinner /> {t('export.burn.searching')}
        </p>
      ) : null}

      {noTool ? (
        <div className="space-y-3 rounded-lg border border-border p-3 text-sm" data-testid="burn-tool-missing">
          <p className="flex items-center gap-2 font-medium">
            <TriangleAlert className="size-4 text-accent-text" /> {t('export.burn.toolMissing')}
          </p>
          <p className="text-muted-foreground">{t('export.burn.toolMissingHint')}</p>
          <Button variant="secondary" onClick={() => window.muninn.showInFolder(iso)}>
            <FolderOpen /> {t('export.finished.openFolder')}
          </Button>
          {devices?.installHint ? (
            <details className="text-xs text-muted-foreground">
              <summary className="flex h-8 cursor-pointer items-center">{t('export.burn.howToInstall')}</summary>
              <p className="mb-2">{t('export.burn.howToInstallHint')}</p>
              <code className="block select-text rounded-md bg-raised px-3 py-2 font-mono text-xs text-foreground">{devices.installHint}</code>
            </details>
          ) : null}
        </div>
      ) : null}

      {devices && devices.drives.length === 0 ? (
        <div className="rounded-lg border border-border p-3 text-sm">
          <p className="font-medium">{t('export.burn.noDrives')}</p>
          <p className="text-muted-foreground">{kind === 'dvd' ? t('export.burn.noDrivesHintDvd') : t('export.burn.noDrivesHint')}</p>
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
          <Button
            variant="ghost"
            disabled={slowLook}
            onClick={() => {
              setLooking(true);
              void refresh().finally(() => setLooking(false));
            }}
          >
            {slowLook ? <Spinner /> : <RefreshCw />} {t('export.burn.lookAgain')}
          </Button>
        </div>
      ) : null}

      {drive ? (
        <div className={cn('rounded-lg border px-3 py-2.5 text-sm', problem ? 'border-destructive/50' : 'border-border')} aria-live="polite">
          {problem ? (
            <p>{problem}</p>
          ) : (
            <p>
              {t('export.burn.imageFits', { size: isoBytes ? sizeLabel(isoBytes) : '…' })}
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
