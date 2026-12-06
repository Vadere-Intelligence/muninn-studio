import { useEffect, useRef, useState } from 'react';
import type { CoverDesign, CoverFormatId } from '@/lib/covers';
import { rpc } from '@/lib/rpc';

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
}

/** The picture of one format for a design, redrawn (after a short pause) when the design changes. A reply that comes late is dropped. */
export function useCoverPreview(design: CoverDesign | null, format: CoverFormatId, measures: CoverMeasures, maxSide: number, guides = false): PreviewState {
  const [state, setState] = useState<PreviewState>({ png: null, warnings: [], loading: true, failed: false });
  const token = useRef(0);
  const key = JSON.stringify([design, format, measures, maxSide, guides]);
  useEffect(() => {
    if (!design || !design.hero) {
      return;
    }
    const mine = ++token.current;
    setState((s) => ({ ...s, loading: true }));
    const timer = window.setTimeout(() => {
      rpc<{ png: string; warnings: string[] }>('covers.preview', { design, format, maxSide, guides, options: measures })
        .promise.then((r) => {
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
    return () => window.clearTimeout(timer);
    // the key holds everything the picture depends on
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);
  return state;
}
