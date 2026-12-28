// The AI models as the page sees them: what is installed, what a download would add, and the hook that drives a download.
import { useCallback, useEffect, useRef, useState } from 'react';
import type { ModelsDownloadResult, ModelsProgress, ModelsSnapshot } from '@shared/api';
import { MODEL_PACKS, packBytes, resolvePacks, type ModelPack } from '@shared/models';
import { f, t } from './i18n';

export type PackView = { pack: ModelPack; status: 'installed' | 'partial' | 'missing'; bytesOnDisk: number };

/** Every pack of the bundled list with what is on disk. A pack the snapshot does not know counts as missing. */
export function packViews(snapshot: ModelsSnapshot | null): PackView[] {
  return MODEL_PACKS.map((pack) => {
    const state = snapshot?.packs.find((p) => p.id === pack.id);
    return { pack, status: state?.status ?? 'missing', bytesOnDisk: state?.bytesOnDisk ?? 0 };
  });
}

/** The packs «Download all» would fetch: the free ones that are not complete. The separately licensed pack is never in it. */
export function missingFreeIds(views: readonly PackView[]): string[] {
  return views.filter((v) => v.pack.download === 'free' && v.status !== 'installed').map((v) => v.pack.id);
}

/** Bytes still to download for these pack ids (the packs they need included, what is already on disk left out). */
export function bytesToDownload(ids: readonly string[], views: readonly PackView[], packs: readonly ModelPack[] = MODEL_PACKS): number {
  let total = 0;
  for (const pack of resolvePacks(ids, packs)) {
    const view = views.find((v) => v.pack.id === pack.id);
    if (view?.status === 'installed') {
      continue;
    }
    total += Math.max(0, packBytes(pack) - (view?.bytesOnDisk ?? 0));
  }
  return total;
}

/** The sentence for a download that did not finish ('' when it was cancelled or went well). */
export function downloadMessage(result: ModelsDownloadResult): string {
  if (result.ok) {
    return t('models.done');
  }
  if (result.cancelled) {
    return t('models.cancelled');
  }
  if (result.code === 'disk-full' && result.needBytes !== undefined && result.freeBytes !== undefined) {
    // Checked before anything was fetched: say how much it needs and how much there is.
    return t('models.error.diskFullSizes', { need: f.bytes(result.needBytes), free: f.bytes(result.freeBytes) });
  }
  return t(`models.error.${result.code}` as 'models.error.network', { file: result.file });
}

export interface ModelsController {
  snapshot: ModelsSnapshot | null;
  views: PackView[];
  /** Ids being downloaded now (empty when idle). */
  active: string[];
  progress: ModelsProgress | null;
  /** The outcome of the last download, or why the state could not be read. */
  message: { text: string; failed: boolean } | null;
  start(ids: string[]): Promise<void>;
  cancel(): void;
  refresh(): Promise<void>;
  cancelling: boolean;
}

/** Reads what is installed and runs downloads. `onFinished` is called after each download (finished, failed or cancelled), once the state is fresh. */
export function useModels(onFinished?: () => void): ModelsController {
  const [snapshot, setSnapshot] = useState<ModelsSnapshot | null>(null);
  const [active, setActive] = useState<string[]>([]);
  const [progress, setProgress] = useState<ModelsProgress | null>(null);
  const [message, setMessage] = useState<{ text: string; failed: boolean } | null>(null);
  const [cancelling, setCancelling] = useState(false);
  const alive = useRef(true);
  const starting = useRef(false);
  const finished = useRef(onFinished);
  finished.current = onFinished;

  const refresh = useCallback(async () => {
    try {
      const next = await window.muninn.models.states();
      if (alive.current) {
        setSnapshot(next);
        // A download started elsewhere (or before this screen opened) is shown as it is: its packs, its progress, a working Cancel.
        setActive(next.download?.ids ?? []);
        if (next.download?.progress) {
          setProgress(next.download.progress);
        }
      }
    } catch {
      if (alive.current) {
        setMessage({ text: t('models.loadFailed'), failed: true });
      }
    }
  }, []);

  useEffect(() => {
    alive.current = true;
    void refresh();
    const offProgress = window.muninn.models.onProgress((p) => setProgress(p));
    // The end of a download this screen did not start itself (it started it itself: `start` handles its own end).
    const offFinished = window.muninn.models.onFinished((result) => {
      if (!alive.current || starting.current) {
        return;
      }
      setActive([]);
      setProgress(null);
      setCancelling(false);
      setMessage({ text: downloadMessage(result), failed: !result.ok && !result.cancelled });
      void refresh().then(() => finished.current?.());
    });
    return () => {
      alive.current = false;
      offProgress();
      offFinished();
    };
  }, [refresh]);

  const start = useCallback(
    async (ids: string[]): Promise<void> => {
      setMessage(null);
      setProgress(null);
      setCancelling(false);
      setActive(resolvePacks(ids).map((p) => p.id));
      starting.current = true;
      let result: ModelsDownloadResult;
      try {
        result = await window.muninn.models.download(ids);
      } catch {
        result = { ok: false, cancelled: false, code: 'write', file: '' };
      }
      starting.current = false;
      await refresh();
      if (!alive.current) {
        return;
      }
      setActive([]);
      setProgress(null);
      setCancelling(false);
      setMessage({ text: downloadMessage(result), failed: !result.ok && !result.cancelled });
      finished.current?.();
    },
    [refresh],
  );

  const cancel = useCallback(() => {
    setCancelling(true);
    window.muninn.models.cancel();
  }, []);

  return { snapshot, views: packViews(snapshot), active, progress, message, start, cancel, refresh, cancelling };
}
