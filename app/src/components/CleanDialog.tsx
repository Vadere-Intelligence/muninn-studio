import { CheckCircle2, FileAudio, FileVideo, FolderOpen, Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { PanelShell, remainingText } from '@/components/ExportShell';
import { timeText, type EstimateInput } from '@/lib/estimate';
import { friendlyError } from '@/lib/errors';
import { baseName, clock } from '@/lib/format';
import { useJobs, useKeepAwake } from '@/lib/jobs';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent } from '@/lib/types';
import { markBusy } from '@/lib/busy';
import { useSlow } from '@/lib/slow';
import { useT } from '@/lib/i18n';
import { useServerCapabilities } from '@/lib/serverInfo';
import { PowerOption } from '@/components/PowerOption';

type Stabilize = 'off' | 'soft' | 'normal' | 'strong';
type ImageNoise = 'off' | 'light' | 'strong';

export interface CleanChoice {
  audioNoise: boolean;
  normalize: boolean;
  stabilize: Stabilize;
  imageNoise: ImageNoise;
}

export const DEFAULT_CLEAN: CleanChoice = { audioNoise: true, normalize: false, stabilize: 'off', imageNoise: 'off' };

/** The `options` of `media.clean`. */
export function cleanOptions(c: CleanChoice, video: boolean): Record<string, unknown> {
  return { audioNoise: c.audioNoise, normalize: c.normalize, ...(video ? { stabilize: c.stabilize, imageNoise: c.imageNoise } : {}) };
}

/** Is anything chosen that the file can use? */
export function hasWork(c: CleanChoice, video: boolean): boolean {
  return c.audioNoise || c.normalize || (video && (c.stabilize !== 'off' || c.imageNoise !== 'off'));
}

export function cleanEstimateInput(c: CleanChoice, video: boolean, seconds: number): EstimateInput {
  return { kind: 'clean', quantity: seconds, clean: { video, audioNoise: c.audioNoise, normalize: c.normalize, stabilize: video && c.stabilize !== 'off', imageNoise: video && c.imageNoise !== 'off' } };
}

type Phase = { name: 'config' } | { name: 'running'; fraction: number; stage: string; started: number } | { name: 'done'; path: string; seconds: number } | { name: 'error'; message: string };

interface Picked {
  path: string;
  video: boolean;
  seconds: number;
}

function Row({ title, hint, children }: { title: string; hint: string; children: React.ReactNode }): React.JSX.Element {
  return (
    <div className="flex min-h-10 items-center justify-between gap-4">
      <div className="min-w-0">
        <div className="text-sm font-medium">{title}</div>
        <div className="text-xs text-muted-foreground">{hint}</div>
      </div>
      {children}
    </div>
  );
}

function CleanBody({ onClose, initial }: { onClose: () => void; initial?: Picked }): React.JSX.Element {
  const { t } = useT();
  const jobs = useJobs();
  const [picked, setPicked] = useState<Picked | null>(initial ?? null);
  const [choice, setChoice] = useState<CleanChoice>(DEFAULT_CLEAN);
  // Without the stabiliser on this computer the engine refuses a clean-up that asks for it: the choice stays at «No».
  const canStabilize = useServerCapabilities()?.stabilize !== false;
  useEffect(() => {
    if (!canStabilize) {
      setChoice((c) => (c.stabilize === 'off' ? c : { ...c, stabilize: 'off' }));
    }
  }, [canStabilize]);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [reading, setReading] = useState(false);
  const slowRead = useSlow(reading);
  const [stopping, setStopping] = useState(false);
  const call = useRef<{ cancel: () => void } | null>(null);
  const [, tick] = useState(0);
  const running = phase.name === 'running';
  useKeepAwake('clean', running);
  useEffect(() => {
    markBusy('clean', running ? t('tools.clean.busy') : null);
    if (!running) {
      return;
    }
    const timer = window.setInterval(() => tick((n) => n + 1), 1000);
    return () => {
      window.clearInterval(timer);
      markBusy('clean', null);
    };
  }, [running]);
  useEffect(() => () => call.current?.cancel(), []);

  const set = <K extends keyof CleanChoice>(key: K, value: CleanChoice[K]): void => setChoice((c) => ({ ...c, [key]: value }));

  const pick = async (): Promise<void> => {
    const path = await window.muninn.pickMediaFile();
    if (!path) {
      return;
    }
    setReading(true);
    try {
      const info = await rpc<{ kind: 'photo' | 'video' | 'audio'; duration: number }>('media.info', { path }).promise;
      if (info.kind === 'photo') {
        toast.error(t('tools.clean.photoTitle'), { description: t('tools.clean.photoHint') });
        return;
      }
      setPicked({ path, video: info.kind === 'video', seconds: info.duration });
    } catch (e) {
      toast.error(t('tools.clean.openFailed'), { description: friendlyError(e) });
    } finally {
      setReading(false);
    }
  };

  const params = picked ? { path: picked.path, options: cleanOptions(choice, picked.video) } : null;
  const input = picked ? cleanEstimateInput(choice, picked.video, picked.seconds) : null;
  const ready = picked !== null && hasWork(choice, picked.video);

  const start = async (): Promise<void> => {
    if (!params || !picked) {
      return;
    }
    if (jobs.running) {
      toast(t('tools.clean.queueBusy'), { description: t('tools.clean.queueBusyHint') });
      return;
    }
    const started = Date.now();
    setStopping(false);
    setPhase({ name: 'running', fraction: 0, stage: 'cleaning', started });
    const handle = rpc<{ path: string }>('media.clean', params, (p: ProgressEvent) => setPhase({ name: 'running', fraction: p.total > 0 ? p.done / p.total : 0, stage: p.stage, started }));
    call.current = handle;
    try {
      const r = await handle.promise;
      const seconds = (Date.now() - started) / 1000;
      jobs.record(cleanEstimateInput(choice, picked.video, picked.seconds), seconds);
      setPhase({ name: 'done', path: r.path, seconds });
      jobs.afterDirect(true);
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'config' });
        toast(t('tools.clean.cancelled'));
      } else {
        setPhase({ name: 'error', message: friendlyError(e) });
      }
    }
  };

  const enqueue = (): void => {
    if (!params || !picked || !input) {
      return;
    }
    jobs.enqueue({ kind: 'clean', title: t('tools.clean.queueTitle', { name: baseName(picked.path) }), detail: picked.video ? t('tools.clean.queueDetailVideo') : t('tools.clean.queueDetailAudio'), method: 'media.clean', params, allow: [picked.path], input });
    toast.success(t('tools.clean.queued'), { action: { label: t('tools.clean.viewQueue'), onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  if (phase.name === 'running') {
    const left = remainingText((Date.now() - phase.started) / 1000, phase.fraction);
    return (
      <PanelShell
        footer={
          <Button
            variant="ghost"
            disabled={stopping}
            onClick={() => {
              setStopping(true);
              call.current?.cancel();
            }}
          >
            {stopping ? <Spinner /> : null}
            {stopping ? t('misc.working.cancelling') : t('common.cancel')}
          </Button>
        }
      >
        <div className="space-y-5">
          <div>
            <p className="font-medium" aria-live="polite">
              {phase.stage === 'analysing' ? t('tools.clean.analysing') : t('tools.clean.cleaning')}
            </p>
            <p className="text-sm text-muted-foreground tabular">{Math.round(phase.fraction * 100)} %</p>
          </div>
          <Progress value={phase.fraction} label={t('tools.clean.progressLabel')} />
          <p className="text-xs text-muted-foreground tabular">{left ?? t('tools.clean.calculating')}</p>
        </div>
      </PanelShell>
    );
  }

  if (phase.name === 'done') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="secondary" onClick={() => window.muninn.showInFolder(phase.path)}>
              <FolderOpen /> {t('tools.clean.showInFolder')}
            </Button>
            <Button variant="primary" onClick={onClose}>
              {t('common.close')}
            </Button>
          </>
        }
      >
        <div className="flex items-start gap-3" data-testid="clean-done">
          <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
          <div className="min-w-0 text-sm">
            <p className="font-medium">{t('tools.clean.doneTitle')}</p>
            <p className="select-text break-all text-muted-foreground">{baseName(phase.path)}</p>
            <p className="text-muted-foreground">{t('tools.clean.doneBody', { time: clock(phase.seconds) })}</p>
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
              {t('tools.clean.retry')}
            </Button>
          </>
        }
      >
        <p className="select-text text-sm text-destructive">{t('tools.clean.failed', { message: phase.message })}</p>
      </PanelShell>
    );
  }

  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            {t('common.cancel')}
          </Button>
          <Button variant="secondary" disabled={!ready} onClick={enqueue}>
            {t('tools.clean.addToQueue')}
          </Button>
          <Button variant="primary" disabled={!ready} onClick={() => void start()}>
            {t('tools.clean.clean')}
          </Button>
        </>
      }
    >
      <div className="space-y-5">
        <button type="button" disabled={slowRead} aria-busy={slowRead} onClick={() => void pick()} className="flex w-full items-center gap-3 rounded-lg bg-raised px-3 py-3 text-left hover:bg-border" data-testid="clean-pick">
          {slowRead ? <Spinner className="size-5 text-accent-text" /> : picked ? picked.video ? <FileVideo className="size-5 shrink-0 text-accent-text" /> : <FileAudio className="size-5 shrink-0 text-accent-text" /> : <Sparkles className="size-5 shrink-0 text-muted-foreground" />}
          <span className="min-w-0 flex-1">
            <span className="block truncate text-sm font-medium">{slowRead ? t('tools.clean.opening') : picked ? baseName(picked.path) : t('tools.clean.pick')}</span>
            <span className="block text-xs text-muted-foreground">{picked ? t('tools.clean.pickedHint', { kind: picked.video ? t('tools.clean.kindVideo') : t('tools.clean.kindAudio'), time: clock(picked.seconds) }) : t('tools.clean.noFilmNeeded')}</span>
          </span>
        </button>
        <div className="space-y-3">
          <Row title={t('tools.clean.audioNoise')} hint={t('tools.clean.audioNoiseHint')}>
            <Switch checked={choice.audioNoise} onCheckedChange={(v) => set('audioNoise', v)} aria-label={t('tools.clean.audioNoise')} />
          </Row>
          <Row title={t('tools.clean.normalize')} hint={t('tools.clean.normalizeHint')}>
            <Switch checked={choice.normalize} onCheckedChange={(v) => set('normalize', v)} aria-label={t('tools.clean.normalize')} />
          </Row>
          {picked?.video ? (
            <>
              <div className="space-y-1.5">
                <div className="text-sm font-medium">{t('tools.clean.stabilize')}</div>
                <Segmented<Stabilize> label={t('tools.clean.stabilize')} fill disabled={!canStabilize} value={canStabilize ? choice.stabilize : 'off'} onChange={(v) => set('stabilize', v)} options={[{ value: 'off', label: t('tools.clean.no') }, { value: 'soft', label: t('tools.clean.soft') }, { value: 'normal', label: t('tools.clean.normal') }, { value: 'strong', label: t('tools.clean.strong') }]} />
                {!canStabilize ? <p className="text-xs text-muted-foreground" data-testid="stabilize-unavailable">{t('tools.stabilize.unavailable')}</p> : null}
              </div>
              <div className="space-y-1.5">
                <div className="text-sm font-medium">{t('tools.clean.imageNoise')}</div>
                <Segmented<ImageNoise> label={t('tools.clean.imageNoise')} fill value={choice.imageNoise} onChange={(v) => set('imageNoise', v)} options={[{ value: 'off', label: t('tools.clean.no') }, { value: 'light', label: t('tools.clean.light') }, { value: 'strong', label: t('tools.clean.strong') }]} />
              </div>
            </>
          ) : null}
        </div>
        {picked ? <p className="text-xs text-muted-foreground tabular">{t(picked.video ? 'tools.clean.outputVideo' : 'tools.clean.outputAudio', { estimate: input ? `${timeText(jobs.estimate(input))} · ` : '', name: baseName(picked.path).replace(/(\.[^.]+)?$/, `${t('tools.clean.cleanSuffix')}$1`) })}</p> : null}
        <PowerOption className="border-t border-border pt-4" />
      </div>
    </PanelShell>
  );
}

/** «Limpiar un archivo»: audio or video, no film needed. */
export function CleanDialog(): React.JSX.Element {
  const { t } = useT();
  const { cleanOpen, setCleanOpen } = useJobs();
  return (
    <Dialog open={cleanOpen} onOpenChange={setCleanOpen}>
      <DialogContent title={t('tools.clean.title')} description={t('tools.clean.description')} bodyClassName="flex min-h-0 flex-1 flex-col" className="flex h-[min(640px,calc(100vh-48px))] w-[min(580px,calc(100vw-48px))] flex-col" data-testid="clean-dialog">
        {cleanOpen ? <CleanBody onClose={() => setCleanOpen(false)} /> : null}
      </DialogContent>
    </Dialog>
  );
}
