import type { Look, PerspectiveFix } from 'muninn-renderer';
import type { TKey } from '../locales';
import { t } from './i18n';

// Editor logic of «Perspectiva»: the three sliders and the «Automático» button. Pure functions over the `Look` data, so the panel stays thin and the
// behaviour is unit tested. What the numbers do to the picture lives in the renderer (renderer/src/geometry.ts).

export type PerspectiveKey = keyof PerspectiveFix;

export interface PerspectiveSliderDef {
  key: PerspectiveKey;
  /** The name, in the language of the app. */
  label: string;
  min: number;
  max: number;
  step: number;
}

export const PERSPECTIVE_SLIDERS: PerspectiveSliderDef[] = [
  { key: 'vertical', get label() { return t('inspector.perspective.vertical'); }, min: -1, max: 1, step: 0.01 },
  { key: 'horizontal', get label() { return t('inspector.perspective.horizontal'); }, min: -1, max: 1, step: 0.01 },
  { key: 'distortion', get label() { return t('inspector.perspective.distortion'); }, min: -1, max: 1, step: 0.01 },
];

const KEYS: PerspectiveKey[] = ['vertical', 'horizontal', 'distortion'];
const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));
const round2 = (v: number): number => Math.round(v * 100) / 100;

/** The fix with the zero fields dropped; null when nothing is left (so the project file stays small and an old photo stays an old photo). */
export function tidyPerspective(p: PerspectiveFix | null | undefined): PerspectiveFix | null {
  if (!p) {
    return null;
  }
  const out: PerspectiveFix = {};
  for (const k of KEYS) {
    const v = p[k];
    if (typeof v === 'number' && Number.isFinite(v) && round2(clamp(v, -1, 1)) !== 0) {
      out[k] = round2(clamp(v, -1, 1));
    }
  }
  return Object.keys(out).length === 0 ? null : out;
}

export function hasPerspective(p: PerspectiveFix | null | undefined): boolean {
  return tidyPerspective(p) !== null;
}

/** The fix with one slider changed. */
export function perspectivePatch(current: PerspectiveFix | null | undefined, patch: PerspectiveFix): PerspectiveFix | null {
  return tidyPerspective({ ...(current ?? {}), ...patch });
}

/** Text next to a slider: "+35", "-12", "0". */
export function perspectiveText(value: number): string {
  const v = Math.round(value * 100);
  return v > 0 ? `+${v}` : `${v}`;
}

/** What `perspective.detect` answers. */
export interface PerspectiveEstimate {
  applicable: boolean;
  vertical: number;
  straighten: number;
  confidence: number;
  verticalLines: number;
  horizonLines: number;
  horizonFound: boolean;
  reason: 'noLines' | 'alreadyStraight' | 'unsure' | null;
  seconds?: number;
}

/**
 * The look «Automático» leaves: the vertical keystone and the straighten angle it found. The horizontal slider goes back to 0 (the detector only works the
 * verticals and the horizon) and the lens distortion is kept. The crop goes too: it is a rectangle of the corrected picture, which has just changed.
 * Null when the detector had nothing to propose.
 */
export function autoPatch(look: Look | null | undefined, est: PerspectiveEstimate): Partial<Look> | null {
  if (!est.applicable) {
    return null;
  }
  return {
    perspective: tidyPerspective({ distortion: look?.perspective?.distortion ?? 0, vertical: est.vertical }),
    straighten: Math.round(clamp(est.straighten, -15, 15) * 10) / 10,
    crop: null,
  };
}

/** Catalogue key of the line under the button after a detection. */
export function autoMessageKey(est: PerspectiveEstimate): TKey {
  if (est.applicable) {
    return est.verticalLines >= 2 && Math.abs(est.vertical) >= 0.02 ? 'inspector.perspective.foundKeystone' : 'inspector.perspective.foundRoll';
  }
  if (est.reason === 'alreadyStraight') {
    return 'inspector.perspective.alreadyStraight';
  }
  return est.reason === 'noLines' ? 'inspector.perspective.noLines' : 'inspector.perspective.unsure';
}
