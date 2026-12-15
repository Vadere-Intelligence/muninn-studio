import { useEffect, useRef, useState } from 'react';
import type { CoverDesign, CoverFormatId } from '@/lib/covers';
import { rpc, type CallHandle } from '@/lib/rpc';

export interface CoverMeasures {
  bluraySpineMm: number;
  discInnerMm: number;
}

export interface PreviewState {
  /** A file in the app cache, or null while the first drawing is made. */
  png: string | null;
  warnings: string[];
  loading: boolean;
  failed: boolean;
  /** Draws it again after a failure. */
  retry: () => void;
}

type Drawn = Omit<PreviewState, 'retry'>;

/** The picture of one format for a design, redrawn (after a short pause) when the design changes. A reply that comes late is dropped. */
export function useCoverPreview(design: CoverDesign | null, format: CoverFormatId, measures: CoverMeasures, maxSide: number, guides = false): PreviewState {
  const [state, setState] = useState<Drawn>({ png: null, warnings: [], loading: true, failed: false });
  const token = useRef(0);
  const [attempt, setAttempt] = useState(0);
  const key = JSON.stringify([design, format, measures, maxSide, guides, attempt]);
  useEffect(() => {
    const mine = ++token.current;
    if (!design || !design.hero) {
      // Nothing to draw: not «drawing» for ever either.
      setState({ png: null, warnings: [], loading: false, failed: false });
      return;
    }
    setState((s) => ({ ...s, loading: true, failed: false }));
    let call: CallHandle<unknown> | null = null;
    const timer = window.setTimeout(() => {
      const drawing = rpc<{ png: string; warnings: string[] }>('covers.preview', { design, format, maxSide, guides, options: measures });
      call = drawing;
      drawing.promise
        .then((r) => {
          if (mine === token.current) {
            setState({ png: r.png, warnings: r.warnings, loading: false, failed: false });
          }
        })
        .catch(() => {
          if (mine === token.current) {
            setState((s) => ({ ...s, loading: false, failed: true }));
          }
        });
    }, 180);
    return () => {
      window.clearTimeout(timer);
      // another change came: the eight sheets of this one are not drawn for nobody
      token.current++;
      call?.cancel();
    };
    // the key holds everything the picture depends on
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);
  return { ...state, retry: () => setAttempt((n) => n + 1) };
}
