import { Download } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { formatBytes } from '@shared/format';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Spinner } from '@/components/ui/spinner';
import { refreshAudioTools } from '@/components/audio/useVoices';
import { useT } from '@/lib/i18n';
import type { LibraryDownloadProgress, LibraryDownloadResult, LibraryDownloadState } from '../../../shared/api';

/**
 * «Biblioteca no instalada»: the button that downloads the sound library from inside Muninn (no script). The package is fixed and checked
 * by its SHA-256 (shared/library.ts); while it is not published the button stays disabled and the sentence under it says why.
 * When it is in place the sounds tab lists it at once.
 */
export function LibraryDownload(): React.JSX.Element {
  const { t, locale } = useT();
  const [state, setState] = useState<LibraryDownloadState | null>(null);
  const [progress, setProgress] = useState<LibraryDownloadProgress | null>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [cancelling, setCancelling] = useState(false);

  useEffect(() => {
    let live = true;
    void window.muninn.library
      .state()
      .then((s) => {
        if (!live) {
          return;
        }
        setState(s);
        if (s.running) {
          setBusy(true);
          setProgress(s.running.progress);
        }
      })
      .catch(() => undefined);
    const off = window.muninn.library.onProgress((p) => live && setProgress(p));
    // a panel opened again during a download learns here how it ended (the one that started it also gets the reply of `download()`)
    const offFinished = window.muninn.library.onFinished((r) => {
      if (!live) {
        return;
      }
      setBusy(false);
      setProgress(null);
      if (r.ok) {
        refreshAudioTools();
      } else {
        setMessage(explainRef.current(r));
      }
    });
    return () => {
      live = false;
      off();
      offFinished();
    };
  }, []);

  const explain = (r: LibraryDownloadResult): string | null => {
    if (r.ok || r.cancelled) {
      return null;
    }
    if (r.code === 'disk-full' && r.needBytes && r.freeBytes !== undefined) {
      return t('models.error.diskFullSizes', { need: formatBytes(r.needBytes, locale), free: formatBytes(r.freeBytes, locale) });
    }
    if (r.code === 'network' || r.code === 'http') {
      return t('audio.sounds.download.network');
    }
    if (r.code === 'not-published') {
      return t('audio.sounds.download.notPublished');
    }
    return t('audio.sounds.download.failed');
  };
  const explainRef = useRef(explain);
  explainRef.current = explain;

  const start = async (): Promise<void> => {
    setBusy(true);
    setCancelling(false);
    setMessage(null);
    setProgress(null);
    try {
      const r = await window.muninn.library.download();
      if (r.ok) {
        refreshAudioTools();
      } else {
        setMessage(explain(r));
      }
    } catch {
      setMessage(t('audio.sounds.download.failed'));
    } finally {
      setBusy(false);
    }
  };

  const ready = state?.downloadable === true;
  const label = state?.size ? t('audio.sounds.download.button', { size: formatBytes(state.size, locale) }) : t('audio.sounds.download.buttonNoSize');
  const fraction = progress && progress.total > 0 ? progress.done / progress.total : 0;
  return (
    <div className="space-y-2 pt-1" data-testid="library-download">
      {busy ? (
        <div className="space-y-1.5">
          <Progress value={fraction} label={t('audio.sounds.download.progress')} />
          <div className="flex items-center justify-between gap-2 text-xs text-muted-foreground">
            <span role="status" className="flex items-center gap-1.5">
              <Spinner className="size-3" />
              {progress?.phase === 'unpack' ? t('audio.sounds.download.unpacking') : t('audio.sounds.download.downloading', { percent: Math.round(fraction * 100) })}
            </span>
            <Button variant="ghost" className="h-7 px-2 text-xs" disabled={cancelling} onClick={() => {
              setCancelling(true);
              window.muninn.library.cancel();
            }}>
              {cancelling ? t('misc.working.cancelling') : t('common.cancel')}
            </Button>
          </div>
        </div>
      ) : (
        <Button variant="primary" disabled={!ready} onClick={() => void start()}>
          <Download /> {label}
        </Button>
      )}
      {state && !ready ? <p className="text-xs text-muted-foreground">{t('audio.sounds.download.notPublished')}</p> : null}
      {message ? (
        <p className="text-xs text-destructive" role="alert">
          {message}
        </p>
      ) : null}
    </div>
  );
}
