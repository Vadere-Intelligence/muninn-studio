import { FX_FAMILIES, FX_LIST, PRESETS, type Look } from 'muninn-renderer';
import { useEffect } from 'react';
import { useLookPreviewer } from './lookPreview';

/** A person going through the scenes one after another does not make the tiles of each. */
const SETTLE_MS = 500;

/** What the panels show first: every filter, and the first family of effects. */
export function firstLooks(): (Look | null)[] {
  return [null, ...PRESETS.map((p) => ({ preset: p.id })), ...FX_LIST.filter((fx) => fx.family === FX_FAMILIES[0]).map((fx) => ({ fx: fx.id, fxAmount: fx.amount }))];
}

/** Draws the filters of the selected scene while the person is still on another tab, so «Aspecto» opens with them in place. */
export function usePreparedLooks(thumb: string | null): void {
  const previewer = useLookPreviewer(thumb, null);
  useEffect(() => {
    if (!previewer) {
      return;
    }
    let alive = true;
    const timer = window.setTimeout(() => previewer.prepare(firstLooks(), () => alive), SETTLE_MS);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [previewer]);
}
