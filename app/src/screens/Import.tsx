import { ArrowLeft, Camera, Check, FolderOpen, HardDrive, Images, RefreshCw, ScanLine, Smartphone, Usb } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Brand } from '@/components/Brand';
import { useThumb } from '@/components/library/bits';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { baseName, plural } from '@/lib/format';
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

const KIND_LABEL: Record<ImportDevice['kind'], string> = { camera: 'Cámara', phone: 'Móvil', card: 'Tarjeta de memoria' };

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
  return url ? <img src={url} alt="" draggable={false} className="pop-in size-full object-cover" /> : <span className="breathe block size-full bg-raised" />;
}

/** «Importar de la cámara o el móvil»: what is plugged in, what is new on it, and one button to bring it over. */
export function Import({ theme, toggleTheme, onBack, onOpenLibrary, onNewFilm }: Props): React.JSX.Element {
  const [info, setInfo] = useState<ImportDevicesReply | null>(null);
  const [scanners, setScanners] = useState<ScannersReply | null>(null);
  const [looking, setLooking] = useState(true);
  const [working, setWorking] = useState<{ device: string; progress: ServerProgress | null } | null>(null);
  const [done, setDone] = useState<{ device: string; result: ImportResult } | null>(null);
  const [scanning, setScanning] = useState(false);
  const busy = useRef(false);
  busy.current = working !== null || scanning;

  const look = useCallback((manual = false) => {
    if (manual) {
      setLooking(true);
      void rpc<ScannersReply>('scan.devices', {}).promise.then(setScanners).catch(() => undefined);
    }
    return rpc<ImportDevicesReply>('import.devices', {}).promise
      .then(setInfo)
      .catch((e) => !isCancelled(e) && toast.error('No he podido buscar dispositivos', { description: errorMessage(e) }))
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
    setDone(null);
    setWorking({ device: device.id, progress: null });
    try {
      const result = await rpc<ImportResult>('import.start', { deviceId: device.id }, (p) => p.task === 'import' && setWorking({ device: device.id, progress: p })).promise;
      setDone({ device: device.id, result });
      void rpc('library.scan', {}).promise.catch(() => undefined);
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error('La importación no ha terminado', { description: errorMessage(e) });
      }
    } finally {
      setWorking(null);
      void look();
    }
  }, [look]);

  const changeDestination = useCallback(async () => {
    const path = await window.muninn.pickFolder();
    if (!path) {
      return;
    }
    try {
      const r = await rpc<{ destination: string }>('import.destination', { path }).promise;
      setInfo((i) => (i ? { ...i, destination: r.destination } : i));
    } catch (e) {
      toast.error('No he podido cambiar la carpeta', { description: errorMessage(e) });
    }
  }, []);

  const scanPage = useCallback(async () => {
    setScanning(true);
    try {
      const r = await rpc<{ path: string }>('scan.start', {}).promise;
      toast('Página escaneada', { description: `Guardada como ${baseName(r.path)} y añadida a la biblioteca.`, action: { label: 'Ver biblioteca', onClick: onOpenLibrary } });
      void rpc('library.scan', {}).promise.catch(() => undefined);
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error('No he podido escanear', { description: errorMessage(e) });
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
          <Button variant="ghost" onClick={onBack} aria-label="Volver">
            <ArrowLeft /> Atrás
          </Button>
          <Brand />
        </div>
        <div className="flex items-center gap-2">
          <Button variant="outline" onClick={onOpenLibrary}>
            <Images /> Biblioteca
          </Button>
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      <main className="mx-auto mt-4 flex min-h-0 w-full max-w-[1100px] flex-1 flex-col gap-6 overflow-y-auto pr-1">
        <div>
          <h1 className="font-display text-[clamp(30px,3.6vw,44px)] font-semibold leading-[1.05] tracking-tight">Importar de la cámara o el móvil</h1>
          <p className="mt-2 text-base text-muted-foreground">Muninn copia solo lo que no habías importado, sin repetir nada, y lo deja ordenado por fecha.</p>
        </div>

        <div className="flex flex-wrap items-center gap-3 rounded-xl border border-border bg-surface px-4 py-3 text-sm">
          <FolderOpen className="size-4 shrink-0 text-muted-foreground" />
          <span className="text-muted-foreground">Se guardan en</span>
          <code className="min-w-0 flex-1 select-text truncate font-sans text-foreground" title={info?.destination}>
            {info ? `${info.destination}/AAAA-MM-DD` : '…'}
          </code>
          <Button variant="outline" onClick={() => void changeDestination()} disabled={working !== null}>
            Cambiar carpeta
          </Button>
          <Button variant="ghost" onClick={() => void look(true)} disabled={looking || working !== null}>
            <RefreshCw className={cn(looking && 'animate-spin')} /> Buscar de nuevo
          </Button>
        </div>

        {info === null && looking ? (
          <div className="breathe h-40 rounded-2xl bg-raised" aria-label="Buscando dispositivos" />
        ) : devices.length === 0 ? (
          <NoDevices />
        ) : (
          <ul className="flex flex-col gap-4" aria-label="Dispositivos conectados">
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
                        {KIND_LABEL[d.kind]} ·{' '}
                        {d.new > 0 ? (
                          <span className="font-medium text-foreground">
                            {plural(d.new, 'archivo nuevo', 'archivos nuevos')} ({formatBytes(d.newBytes)})
                          </span>
                        ) : d.total > 0 ? (
                          'Todo importado ya'
                        ) : (
                          'No hay fotos ni vídeos'
                        )}
                        {d.total > d.new ? ` · ${d.total} en total` : ''}
                      </p>
                    </div>
                    <Button variant="primary" size="lg" disabled={d.new === 0 || working !== null} onClick={() => void start(d)}>
                      {mine ? 'Importando…' : d.new > 0 ? `Importar ${d.new}` : 'Nada nuevo'}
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
                      <Progress label="Importando" value={p && p.total > 0 ? p.done / p.total : 0.03} />
                      <p className="text-sm text-muted-foreground tabular">{p && p.total > 0 ? `${p.done} de ${p.total}${p.current ? ` · ${p.current}` : ''}` : 'Preparando la copia…'}</p>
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
  const none = result.copied === 0;
  return (
    <div className="mt-4 flex flex-wrap items-center gap-4 rounded-xl bg-accent/10 p-4" role="status" data-testid="import-done">
      <span className="grid size-10 place-items-center rounded-full bg-accent text-accent-foreground">
        <Check className="size-5" strokeWidth={3} />
      </span>
      <div className="min-w-0 flex-1">
        <p className="font-medium">{none ? 'No había nada nuevo que copiar' : `Listo: ${plural(result.copied, 'archivo copiado', 'archivos copiados')} (${formatBytes(result.bytes)})`}</p>
        <p className="truncate text-sm text-muted-foreground" title={result.destination}>
          {result.destination}
          {result.duplicates > 0 ? ` · ${plural(result.duplicates, 'repetido', 'repetidos')} sin copiar` : ''}
          {result.failed > 0 ? ` · ${plural(result.failed, 'no se pudo copiar', 'no se pudieron copiar')}` : ''}
        </p>
      </div>
      <Button variant="outline" onClick={onOpenLibrary}>
        <Images /> Ver en la biblioteca
      </Button>
      {!none ? (
        <Button variant="primary" onClick={onNewFilm}>
          Hacer una película con esto
        </Button>
      ) : null}
    </div>
  );
}

function NoDevices(): React.JSX.Element {
  return (
    <section aria-label="No hay dispositivos" className="grid gap-6 rounded-2xl border border-dashed border-border p-8 md:grid-cols-[auto_1fr]" data-testid="import-empty">
      <span className="grid size-20 place-items-center rounded-3xl bg-raised text-accent-text">
        <Usb className="size-9" />
      </span>
      <div className="space-y-3">
        <h2 className="font-display text-2xl font-semibold tracking-tight">No veo ninguna cámara ni móvil</h2>
        <ol className="list-decimal space-y-1.5 pl-5 text-muted-foreground marker:text-accent-text">
          <li>Conecta la cámara o el móvil con el cable, o mete la tarjeta SD en el lector.</li>
          <li>En el móvil, elige «Transferir archivos» (MTP) cuando te lo pregunte y desbloquéalo.</li>
          <li>Espera unos segundos: aparecerá aquí solo. Si no, pulsa «Buscar de nuevo».</li>
        </ol>
        <p className="text-sm text-muted-foreground">Muninn busca en las carpetas que monta el sistema (por ejemplo /run/media y los móviles de GNOME y KDE). Tu equipo tiene que mostrar el dispositivo en el gestor de archivos.</p>
      </div>
    </section>
  );
}

function ScannerCard({ info, busy, onScan }: { info: ScannersReply | null; busy: boolean; onScan: () => void }): React.JSX.Element | null {
  if (!info) {
    return <div className="breathe h-24 rounded-2xl bg-raised" aria-label="Buscando escáneres" />;
  }
  const supported = info.supported;
  const device = info.devices[0];
  return (
    <section aria-label="Escáner" className="flex flex-wrap items-center gap-4 rounded-2xl border border-border bg-surface p-5">
      <span className="grid size-14 shrink-0 place-items-center rounded-2xl bg-raised text-muted-foreground">
        <ScanLine className="size-7" />
      </span>
      <div className="min-w-0 flex-1">
        <h2 className="font-display text-xl font-semibold tracking-tight">Escáner</h2>
        <p className="text-sm text-muted-foreground">
          {!supported
            ? 'Este equipo no tiene SANE, el sistema de escáneres de Linux. Instálalo (en Arch: sudo pacman -S sane) y vuelve aquí para escanear fotos en papel.'
            : device
              ? `${device.name}. Pon la foto en el cristal y pulsa Escanear.`
              : 'SANE está instalado pero no encuentro ningún escáner. Enciéndelo, conéctalo y pulsa «Buscar de nuevo».'}
        </p>
      </div>
      {supported && device ? (
        <Button variant="outline" size="lg" onClick={onScan} disabled={busy}>
          {busy ? 'Escaneando…' : 'Escanear una página'}
        </Button>
      ) : null}
    </section>
  );
}
