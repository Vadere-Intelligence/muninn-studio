import { useCallback, useEffect, useRef, useState } from 'react';
import type { SaveState } from '@/lib/session';

/**
 * Feedback next to the control that started a slow edit (a 3D photo, a new style, fitting to the music): busy from the moment it is touched
 * until the session has been away from «Guardado» and is back. An edit the server answers at once (it never leaves «Guardado») stops being
 * busy after a moment; nothing stays busy for more than a minute.
 */
export function useEditBusy(saveState: SaveState): { busy: boolean; start: () => void } {
  const [busy, setBusy] = useState(false);
  const left = useRef(false);
  useEffect(() => {
    if (!busy) {
      return;
    }
    if (saveState !== 'saved') {
      left.current = true;
    } else if (left.current) {
      setBusy(false);
    }
  }, [busy, saveState]);
  useEffect(() => {
    if (!busy) {
      return;
    }
    const quick = window.setTimeout(() => {
      if (!left.current) {
        setBusy(false);
      }
    }, 1500);
    const limit = window.setTimeout(() => setBusy(false), 60000);
    return () => {
      window.clearTimeout(quick);
      window.clearTimeout(limit);
    };
  }, [busy]);
  const start = useCallback(() => {
    left.current = false;
    setBusy(true);
  }, []);
  return { busy, start };
}
