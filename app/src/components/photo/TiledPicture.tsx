import * as React from 'react';
import { useEffect, useRef, useState, useSyncExternalStore } from 'react';
import { drawnBySoftware } from '@/lib/lookPreview';
import type { PhotoInfo } from '@/lib/photoView';
import { PhotoTiles } from '@/lib/photoTiles';
import { PictureTiles, type PhotoPatch } from '@/player/PictureTiles';
import type { ZoomState, ZoomStore } from './useZoomPan';

/** The size of the full photo, so «100 %» is one of its pixels (null until the server has read its header). */
export function usePhotoInfo(path: string | null): PhotoInfo | null {
  const [info, setInfo] = useState<{ path: string; info: PhotoInfo } | null>(null);
  useEffect(() => {
    let alive = true;
    if (path) {
      new PhotoTiles(path).info().then((i) => alive && setInfo({ path, info: i }), () => undefined);
    }
    return () => {
      alive = false;
    };
  }, [path]);
  return info && info.path === path ? info.info : null;
}

/**
 * Width over height of the box a dialog shows the photo in. The reduced picture has whole pixels, so its shape is a little different (1600 x 1067 of a photo
 * of 4608 x 3072): in a box of that shape the rows of the photo took a little more than a pixel each at «100 %», and lost their detail.
 */
export function aspectOf(photo: PhotoInfo | null, picture: number): number {
  return photo ? photo.width / Math.max(1, photo.height) : picture;
}

/** Whether the picture is zoomed in (the component is only drawn again when that changes). */
export function useZoomedIn(store: ZoomStore): boolean {
  return useSyncExternalStore(store.subscribe, () => store.get().view.scale > 1.01);
}

/** A store of the zoom for a dialog that keeps it in its own state. */
export function useZoomStoreOf(state: ZoomState): ZoomStore {
  const [own] = useState(() => {
    const listeners = new Set<() => void>();
    let now = state;
    return {
      get: () => now,
      subscribe: (l: () => void) => {
        listeners.add(l);
        return () => void listeners.delete(l);
      },
      set: (next: ZoomState) => {
        now = next;
        listeners.forEach((l) => l());
      },
    };
  });
  const { view, viewport, fitted } = state;
  useEffect(() => {
    own.set({ view, viewport, fitted });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [own, view.scale, view.x, view.y, viewport.w, viewport.h, fitted.w, fitted.h]);
  return own;
}

const NO_PATCHES: readonly PhotoPatch[] = [];

/**
 * The pixels of the full photo over the picture of a dialog, for the part on screen. It goes inside the box of the picture, after it; `path` null shows
 * nothing (the picture underneath is not the photo as it is in the file). Keep `patches` the same array while they do not change.
 */
export function TiledPicture({ path, patches = NO_PATCHES, zoom, nudge, onWaiting }: { path: string | null; patches?: readonly PhotoPatch[]; zoom: ZoomStore; nudge?: (dx: number, dy: number) => void; onWaiting?: (waiting: boolean) => void }): React.JSX.Element {
  const a = useRef<HTMLCanvasElement>(null);
  const b = useRef<HTMLCanvasElement>(null);
  const tiles = useRef<PictureTiles | null>(null);
  const calls = useRef({ nudge, onWaiting });
  calls.current = { nudge, onWaiting };
  useEffect(() => {
    if (!a.current || !b.current) {
      return;
    }
    const made = new PictureTiles([a.current, b.current], (w) => calls.current.onWaiting?.(w), (dx, dy) => calls.current.nudge?.(dx, dy), drawnBySoftware);
    tiles.current = made;
    made.setZoom(zoom.get());
    const stop = zoom.subscribe(() => made.setZoom(zoom.get()));
    const dialog = a.current.closest('[role="dialog"]');
    const moved = new ResizeObserver(() => made.settle());
    if (dialog) {
      moved.observe(dialog);
      dialog.addEventListener('animationend', made.settle);
    }
    return () => {
      stop();
      moved.disconnect();
      dialog?.removeEventListener('animationend', made.settle);
      made.dispose();
      tiles.current = null;
    };
  }, [zoom]);
  useEffect(() => {
    tiles.current?.setPhoto(path, patches);
  }, [path, patches, zoom]);
  return (
    <>
      <canvas ref={a} aria-hidden="true" data-testid="photo-tiles" className="pointer-events-none absolute inset-0 size-full" style={{ visibility: 'hidden' }} />
      <canvas ref={b} aria-hidden="true" data-testid="photo-tiles" className="pointer-events-none absolute inset-0 size-full" style={{ visibility: 'hidden' }} />
    </>
  );
}
