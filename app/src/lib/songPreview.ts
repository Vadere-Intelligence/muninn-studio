import { useCallback, useEffect, useRef, useState } from 'react';
import { fileUrl, rpc } from '@/lib/rpc';

/** Stops whatever is being listened to. Only one thing is heard at a time, whichever list it was started from. */
let stopCurrent: (() => void) | null = null;

export function stopSongPreview(): void {
  stopCurrent?.();
}

/** A copy of one of the person's songs that the interface may play (it only reads its own cache). */
export async function songPreviewPath(file: string): Promise<string> {
  return (await rpc<{ path: string }>('media.songPreview', { file }).promise).path;
}

/** A copy of a song or sound of Muninn's library that the interface may play. */
export async function libraryPreviewPath(id: string): Promise<string> {
  return (await rpc<{ path: string }>('library.preview', { id }).promise).path;
}

export interface SongPreview {
  /** The key of what is being heard, or null. */
  playing: string | null;
  /** The key of what is about to be heard (the engine is preparing it), or null. */
  starting: string | null;
  /** Plays `key` from the start, or stops it when it is already on. `path` finds the file to play. */
  toggle: (key: string, path: () => Promise<string>) => Promise<void>;
  stop: () => void;
}

/** Listening to the songs of a list. `onStart` runs just before one is heard (the editor pauses the film); `onError` when it cannot be. */
export function useSongPreview({ onStart, onError }: { onStart?: () => void; onError: (e: unknown) => void }): SongPreview {
  const [playing, setPlaying] = useState<string | null>(null);
  const [starting, setStarting] = useState<string | null>(null);
  const audio = useRef<HTMLAudioElement | null>(null);
  const active = useRef<string | null>(null);
  // Each press is a new turn: a song that took long to get ready is not heard when something else was asked for meanwhile.
  const turn = useRef(0);
  const callbacks = useRef({ onStart, onError });
  callbacks.current = { onStart, onError };

  const stop = useCallback((): void => {
    turn.current++;
    active.current = null;
    audio.current?.pause();
    setPlaying(null);
    setStarting(null);
    if (stopCurrent === stop) {
      stopCurrent = null;
    }
  }, []);
  useEffect(() => stop, [stop]);

  const toggle = useCallback(
    async (key: string, path: () => Promise<string>): Promise<void> => {
      const same = active.current === key;
      stopSongPreview();
      if (same) {
        return;
      }
      stopCurrent = stop;
      active.current = key;
      const mine = ++turn.current;
      setStarting(key);
      try {
        const file = await path();
        if (turn.current !== mine) {
          return;
        }
        callbacks.current.onStart?.();
        const el = (audio.current ??= new Audio());
        el.src = fileUrl(file);
        el.onended = stop;
        await el.play();
        if (turn.current === mine) {
          setStarting(null);
          setPlaying(key);
        }
      } catch (e) {
        if (turn.current === mine) {
          stop();
          callbacks.current.onError(e);
        }
      }
    },
    [stop],
  );

  return { playing, starting, toggle, stop };
}
