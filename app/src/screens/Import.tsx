import { ArrowLeft, Camera, Check, FolderOpen, HardDrive, Images, RefreshCw, ScanLine, Smartphone, Usb } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Brand } from '@/components/Brand';
import { useThumb } from '@/components/library/bits';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import { markBusy } from '@/lib/busy';
import { baseName } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { formatBytes, type ImportDevice, type ImportDevicesReply, type ImportResult, type ScannersReply } from '@/lib/library';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Theme } from '@/lib/theme';
import type { Progress as ServerProgress } from '@/lib/types';
import { cn } from '@/lib/utils';

interface Props {
  theme: Theme;
  toggleTheme: () => void;
  onBack: () => void;
  onOpenLibrary: () => void;
  onNewFilm: (folder: string, count: number) => void;
}

function DeviceIcon({ kind }: { kind: ImportDevice['kind'] }): React.JSX.Element {
  const Icon = kind === 'camera' ? Camera : kind === 'phone' ? Smartphone : HardDrive;
  return (
    <span className="grid size-14 shrink-0 place-items-center rounded-2xl bg-raised text-accent-text">
      <Icon className="size-7" />
    </span>
  );
}

function Sample({ path }: { path: string }): React.JSX.Element {
  const url = useThumb(path, 240);
  return url ? <img src={url} alt="" draggable={false} className="pop-in size-full object-cover" /> : <Skeleton className="size-full rounded-none" />;
}

/** «Importar de la cámara o el móvil»: what is plugged in, what is new on it, and one button to bring it over. */
export function Import({ theme, toggleTheme, onBack, onOpenLibrary, onNewFilm }: Props): React.JSX.Element {
  const { t } = useT();
  const [info, setInfo] = useState<ImportDevicesReply | null>(null);
  const [scanners, setScanners] = useState<ScannersReply | null>(null);
  const [looking, setLooking] = useState(true);
  const [working, setWorking] = useState<{ device: string; progress: ServerProgress | null } | null>(null);
  const [done, setDone] = useState<{ device: string; result: ImportResult } | null>(null);
  const [scanning, setScanning] = useState(false);
  const [stopping, setStopping] = useState(false);
  const busy = useRef(false);
  busy.current = working !== null || scanning;
  /** The copy in progress, so it can be cancelled (and is, when the screen is left). */
  const copying = useRef<{ cancel: () => void } | null>(null);

  const look = useCallback((manual = false) => {
    if (manual) {
      setLooking(true);
      void rpc<ScannersReply>('scan.devices', {}).promise.then(setScanners).catch(() => undefined);
    }
    return rpc<ImportDevicesReply>('import.devices', {}).promise
      .then(setInfo)
      .catch((e) => !isCancelled(e) && toast.error(t('start.import.error.search'), { description: errorMessage(e) }))
      .finally(() => setLooking(false));
  }, []);

  useEffect(() => {
    void look();
    // SANE can take a few seconds to answer: the cameras do not wait for it
    void rpc<ScannersReply>('scan.devices', {}).promise.then(setScanners).catch(() => undefined);
    // a card plugged in while the screen is open shows up without pressing anything
    const id = window.setInterval(() => {
      if (!busy.current) {
        void look();
      }
    }, 5000);
    return () => window.clearInterval(id);
  }, [look]);

  const start = useCallback(async (device: ImportDevice) => {
    if (copying.current) {
      return;
    }
    setDone(null);
    setWorking({ device: device.id, progress: null });
    // Work in progress: closing the window asks first.
    markBusy('import', t('start.import.busy', { name: device.name }));
    const job = rpc<ImportResult>('import.start', { deviceId: device.id }, (p) => p.task === 'import' && setWorking({ device: device.id, progress: p }));
    copying.current = job;
    try {
      const result = await job.promise;
      setDone({ device: device.id, result });
      void rpc('library.scan', {}).promise.catch(() => undefined);
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('start.import.error.failed'), { description: errorMessage(e) });
      }
    } finally {
      if (copying.current === job) {
        copying.current = null;
        markBusy('import', null);
        setWorking(null);
        setStopping(false);
        void look();
      }
    }
  }, [look]);

  // Leaving the screen stops the copy: nothing would show its progress or let it be stopped any more.
  useEffect(
    () => () => {
      copying.current?.cancel();
      copying.current = null;
      markBusy('import', null);
    },
    [],
  );

  const cancelImport = useCallback(() => {
    setStopping(true);
    copying.current?.cancel();
  }, []);

  const changeDestination = useCallback(async () => {
    // A folder to write into: the main process lets the engine copy there only once it was chosen in this dialog.
    const path = await window.muninn.pickOutputFolder();
    if (!path) {
      return;
    }
    try {
      const r = await rpc<{ destination: string }>('import.destination', { path }).promise;
      setInfo((i) => (i ? { ...i, destination: r.destination } : i));
    } catch (e) {
      toast.error(t('start.import.error.destination'), { description: errorMessage(e) });
    }
  }, []);

  const scanPage = useCallback(async () => {
    setScanning(true);
    try {
      const r = await rpc<{ path: string }>('scan.start', {}).promise;
      toast(t('start.import.scanned'), { description: t('start.import.scannedBody', { name: baseName(r.path) }), action: { label: t('start.import.viewLibrary'), onClick: onOpenLibrary } });
      void rpc('library.scan', {}).promise.catch(() => undefined);
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('start.import.error.scan'), { description: errorMessage(e) });
      }
    } finally {
      setScanning(false);
    }
  }, [onOpenLibrary]);

  const devices = info?.devices ?? [];

  return (
    <div className="screen-in flex h-full flex-col px-12 pb-6 pt-4">
      <header className="mx-auto flex h-12 w-full max-w-[1100px] items-center justify-between">
        <div className="flex items-center gap-4">
          <Button variant="ghost" onClick={onBack} aria-label={t('start.import.back')}>
            <ArrowLeft /> {t('start.import.backButton')}
          </Button>
          <Brand />
        </div>
        <div className="flex items-center gap-2">
          <Button variant="outline" onClick={onOpenLibrary}>
            <Images /> {t('start.import.library')}
          </Button>
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      <main className="mx-auto mt-4 flex min-h-0 w-full max-w-[1100px] flex-1 flex-col gap-6 overflow-y-auto pr-1">
        <div>
          <h1 className="font-display text-[clamp(30px,3.6vw,44px)] font-semibold leading-[1.05] tracking-tight">{t('start.import.title')}</h1>
          <p className="mt-2 text-base text-muted-foreground">{t('start.import.subtitle')}</p>
        </div>

        <div className="flex flex-wrap items-center gap-3 rounded-xl border border-border bg-surface px-4 py-3 text-sm">
          <FolderOpen className="size-4 shrink-0 text-muted-foreground" />
          <span className="text-muted-foreground">{t('start.import.savedIn')}</span>
          <code className="min-w-0 flex-1 select-text truncate font-sans text-foreground" title={info?.destination}>
            {info ? t('start.import.folderPattern', { destination: info.destination }) : '…'}
          </code>
          <Button variant="outline" onClick={() => void changeDestination()} disabled={working !== null}>
            {t('start.import.changeFolder')}
          </Button>
          <Button variant="ghost" onClick={() => void look(true)} disabled={looking || working !== null}>
            <RefreshCw className={cn(looking && 'animate-spin')} /> {t('start.import.lookAgain')}
          </Button>
        </div>

        {info === null && looking ? (
          <DevicePlaceholder />
        ) : devices.length === 0 ? (
          <NoDevices />
        ) : (
          <ul className="flex flex-col gap-4" aria-label={t('start.import.devicesLabel')}>
            {devices.map((d) => {
              const mine = working?.device === d.id;
              const finished = done?.device === d.id ? done.result : null;
              const p = mine ? working?.progress : null;
              return (
                <li key={d.id} className="rounded-2xl border border-border bg-surface p-5" data-testid="import-device">
                  <div className="flex items-center gap-4">
                    <DeviceIcon kind={d.kind} />
                    <div className="min-w-0 flex-1">
                      <h2 className="truncate font-display text-xl font-semibold tracking-tight">{d.name}</h2>
                      <p className="text-sm text-muted-foreground">
                        {t(`start.import.kind.${d.kind}`)} ·{' '}
                        {d.new > 0 ? (
                          <span className="font-medium text-foreground">
                            {t('start.import.newFiles', { count: d.new })} ({formatBytes(d.newBytes)})
                          </span>
                        ) : d.total > 0 ? (
                          t('start.import.allImported')
                        ) : (
                          t('start.import.noMedia')
                        )}
                        {d.total > d.new ? t('start.import.totalSuffix', { count: d.total }) : ''}
                      </p>
                    </div>
                    <Button variant="primary" size="lg" disabled={d.new === 0 || working !== null} onClick={() => void start(d)}>
                      {mine ? t('start.import.importing') : d.new > 0 ? t('start.import.importN', { count: d.new }) : t('start.import.nothingNew')}
                    </Button>
                  </div>
                  {d.sample.length > 0 && !finished ? (
                    <div className="mt-4 flex gap-2 overflow-hidden" aria-hidden="true">
                      {d.sample.slice(0, 8).map((s) => (
                        <div key={s} className="aspect-square h-[88px] shrink-0 overflow-hidden rounded-lg bg-raised">
                          <Sample path={s} />
                        </div>
                      ))}
                    </div>
                  ) : null}
                  {mine ? (
                    <div className="mt-4 space-y-2" role="status" aria-live="polite">
                      <Progress label={t('start.import.progressLabel')} value={p && p.total > 0 ? p.done / p.total : 0.03} />
                      <div className="flex items-center justify-between gap-3">
                        <p className="min-w-0 truncate text-sm text-muted-foreground tabular">{p && p.total > 0 ? `${t('start.import.progress', { done: p.done, total: p.total })}${p.current ? ` · ${p.current}` : ''}` : t('start.import.preparing')}</p>
                        <Button variant="outline" disabled={stopping} onClick={cancelImport}>
                          {stopping ? <Spinner /> : null}
                          {stopping ? t('misc.working.cancelling') : t('start.import.cancel')}
                        </Button>
                      </div>
                    </div>
                  ) : null}
                  {finished ? <Finished result={finished} onOpenLibrary={onOpenLibrary} onNewFilm={() => onNewFilm(finished.destination, finished.copied + finished.skipped)} /> : null}
                </li>
              );
            })}
          </ul>
        )}

        <ScannerCard info={scanners} busy={scanning} onScan={() => void scanPage()} />
      </main>
    </div>
  );
}

function Finished({ result, onOpenLibrary, onNewFilm }: { result: ImportResult; onOpenLibrary: () => void; onNewFilm: () => void }): React.JSX.Element {
  const { t } = useT();
  const none = result.copied === 0;
  return (
    <div className="mt-4 flex flex-wrap items-center gap-4 rounded-xl bg-accent/10 p-4" role="status" data-testid="import-done">
      <span className="grid size-10 place-items-center rounded-full bg-accent text-accent-foreground">
        <Check className="size-5" strokeWidth={3} />
      </span>
      <div className="min-w-0 flex-1">
        <p className="font-medium">{none ? t('start.import.doneNothing') : t('start.import.done', { files: t('start.import.copied', { count: result.copied }), size: formatBytes(result.bytes) })}</p>
        <p className="truncate text-sm text-muted-foreground" title={result.destination}>
          {result.destination}
          {result.duplicates > 0 ? t('start.import.duplicates', { count: result.duplicates }) : ''}
          {result.failed > 0 ? t('start.import.failed', { count: result.failed }) : ''}
        </p>
      </div>
      <Button variant="outline" onClick={onOpenLibrary}>
        <Images /> {t('start.import.viewInLibrary')}
      </Button>
      {!none ? (
        <Button variant="primary" onClick={onNewFilm}>
          {t('start.import.makeFilm')}
        </Button>
      ) : null}
    </div>
  );
}

/** The card of a device while the plugged-in ones are looked for: its icon, name, button and row of pictures in grey. */
function DevicePlaceholder(): React.JSX.Element {
  const { t } = useT();
  return (
    <div role="status" aria-busy="true" aria-label={t('start.import.lookingLabel')} className="rounded-2xl border border-border bg-surface p-5">
      <div className="flex items-center gap-4">
        <Skeleton className="size-14 shrink-0 rounded-2xl" />
        <div className="flex-1 space-y-2">
          <Skeleton className="h-6 w-48" />
          <Skeleton className="h-4 w-72 max-w-full" />
        </div>
        <Skeleton className="h-12 w-40" />
      </div>
      <div className="mt-4 flex gap-2 overflow-hidden">
        {Array.from({ length: 8 }, (_, i) => (
          <Skeleton key={i} className="size-[88px] shrink-0" />
        ))}
      </div>
    </div>
  );
}

function NoDevices(): React.JSX.Element {
  const { t } = useT();
  return (
    <section aria-label={t('start.import.noDevices.label')} className="grid gap-6 rounded-2xl border border-dashed border-border p-8 md:grid-cols-[auto_1fr]" data-testid="import-empty">
      <span className="grid size-20 place-items-center rounded-3xl bg-raised text-accent-text">
        <Usb className="size-9" />
      </span>
      <div className="space-y-3">
        <h2 className="font-display text-2xl font-semibold tracking-tight">{t('start.import.noDevices.title')}</h2>
        <ol className="list-decimal space-y-1.5 pl-5 text-muted-foreground marker:text-accent-text">
          <li>{t('start.import.noDevices.step1')}</li>
          <li>{t('start.import.noDevices.step2')}</li>
          <li>{t('start.import.noDevices.step3')}</li>
        </ol>
        <p className="text-sm text-muted-foreground">{t('start.import.noDevices.note')}</p>
      </div>
    </section>
  );
}

function ScannerCard({ info, busy, onScan }: { info: ScannersReply | null; busy: boolean; onScan: () => void }): React.JSX.Element | null {
  const { t } = useT();
  if (!info) {
    return (
      <div role="status" aria-busy="true" aria-label={t('start.import.scanner.lookingLabel')} className="flex items-center gap-4 rounded-2xl border border-border bg-surface p-5">
        <Skeleton className="size-14 shrink-0 rounded-2xl" />
        <div className="flex-1 space-y-2">
          <Skeleton className="h-6 w-40" />
          <Skeleton className="h-4 w-2/3" />
        </div>
      </div>
    );
  }
  const supported = info.supported;
  const device = info.devices[0];
  return (
    <section aria-label={t('start.import.scanner.label')} className="flex flex-wrap items-center gap-4 rounded-2xl border border-border bg-surface p-5">
      <span className="grid size-14 shrink-0 place-items-center rounded-2xl bg-raised text-muted-foreground">
        <ScanLine className="size-7" />
      </span>
      <div className="min-w-0 flex-1">
        <h2 className="font-display text-xl font-semibold tracking-tight">{t('start.import.scanner.label')}</h2>
        <p className="text-sm text-muted-foreground">
          {!supported
            ? t('start.import.scanner.noSane')
            : device
              ? t('start.import.scanner.ready', { name: device.name })
              : t('start.import.scanner.none')}
        </p>
      </div>
      {supported && device ? (
        <Button variant="outline" size="lg" onClick={onScan} disabled={busy}>
          {busy ? <Spinner /> : null}
          {busy ? t('start.import.scanner.scanning') : t('start.import.scanner.scan')}
        </Button>
      ) : null}
    </section>
  );
}
