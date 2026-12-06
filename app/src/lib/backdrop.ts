import type { BackgroundBlur, LocalMask, MaskRasterData } from 'muninn-renderer';

// Editor logic of «Desenfoque de fondo»: the switch, the three sliders and where the subject selection comes from. Pure functions over the `Look` data.
// What the numbers do to the picture lives in the renderer (renderer/src/backdrop.ts).

export const DEFAULT_AMOUNT = 0.5;
export const DEFAULT_SOFTNESS = 0.4;
export const DEFAULT_BLOOM = 0;

const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));
const round2 = (v: number): number => Math.round(v * 100) / 100;

export function hasRaster(r: MaskRasterData | null | undefined): r is MaskRasterData {
  return !!r && r.width > 0 && r.height > 0 && r.data.length > 0;
}

/** The blur as the project keeps it: null unless it is on and has a subject; numbers that are the defaults are left out. */
export function tidyBackdrop(b: BackgroundBlur | null | undefined): BackgroundBlur | null {
  if (!b || b.enabled !== true || !hasRaster(b.raster)) {
    return null;
  }
  const out: BackgroundBlur = { enabled: true, raster: b.raster };
  const fields: [keyof Pick<BackgroundBlur, 'amount' | 'softness' | 'bloom'>, number][] = [
    ['amount', DEFAULT_AMOUNT],
    ['softness', DEFAULT_SOFTNESS],
    ['bloom', DEFAULT_BLOOM],
  ];
  for (const [k, fallback] of fields) {
    const v = b[k];
    if (typeof v === 'number' && Number.isFinite(v) && round2(clamp01(v)) !== fallback) {
      out[k] = round2(clamp01(v));
    }
  }
  return out;
}

export function backdropPatch(current: BackgroundBlur | null | undefined, patch: Partial<BackgroundBlur>): BackgroundBlur | null {
  return tidyBackdrop({ ...(current ?? {}), ...patch });
}

/** The values the panel shows (defaults filled in). */
export function backdropValues(b: BackgroundBlur | null | undefined): { amount: number; softness: number; bloom: number } {
  return { amount: b?.amount ?? DEFAULT_AMOUNT, softness: b?.softness ?? DEFAULT_SOFTNESS, bloom: b?.bloom ?? DEFAULT_BLOOM };
}

/**
 * The subject selection a local mask of this photo already holds (a «Sujeto» mask, or a «Fondo» one: it keeps the subject's raster and the renderer turns it
 * round), so switching the blur on does not run the model again.
 */
export function subjectRasterFrom(masks: LocalMask[] | null | undefined): MaskRasterData | null {
  for (const m of masks ?? []) {
    if ((m.kind === 'subject' || m.kind === 'background') && hasRaster(m.raster)) {
      return m.raster;
    }
  }
  return null;
}

/** What turning the blur on does: the new settings with the given subject, keeping the sliders the person had. */
export function enableBackdrop(current: BackgroundBlur | null | undefined, raster: MaskRasterData): BackgroundBlur | null {
  return backdropPatch(current, { enabled: true, raster });
}
