import type { Look, LocalMask } from 'muninn-renderer';
import { tidyBackdrop } from './backdrop';
import { cleanCurve, cleanGrading, cleanHsl, cleanMasks } from './develop';
import { tidyPerspective } from './perspective';
import { mapClip } from './edit';
import { f, t } from './i18n';
import type { Film, Project } from './types';

/** Sliders of "Ajustes finos": key, Spanish name, range and the hint under it. */
export interface LookSliderDef {
  key: keyof Look;
  label: string;
  min: number;
  max: number;
  step: number;
}

export const FINE_SLIDERS: LookSliderDef[] = [
  { key: 'exposure', get label() { return t('inspector.look.slider.exposure'); }, min: -2, max: 2, step: 0.05 },
  { key: 'brightness', get label() { return t('inspector.look.slider.brightness'); }, min: -1, max: 1, step: 0.02 },
  { key: 'contrast', get label() { return t('inspector.look.slider.contrast'); }, min: -1, max: 1, step: 0.02 },
  { key: 'highlights', get label() { return t('inspector.look.slider.highlights'); }, min: -1, max: 1, step: 0.02 },
  { key: 'shadows', get label() { return t('inspector.look.slider.shadows'); }, min: -1, max: 1, step: 0.02 },
  { key: 'saturation', get label() { return t('inspector.look.slider.saturation'); }, min: -1, max: 1, step: 0.02 },
  { key: 'vibrance', get label() { return t('inspector.look.slider.vibrance'); }, min: -1, max: 1, step: 0.02 },
  { key: 'warmth', get label() { return t('inspector.look.slider.warmth'); }, min: -1, max: 1, step: 0.02 },
  { key: 'tint', get label() { return t('inspector.look.slider.tint'); }, min: -1, max: 1, step: 0.02 },
  { key: 'clarity', get label() { return t('inspector.look.slider.clarity'); }, min: -1, max: 1, step: 0.02 },
  { key: 'texture', get label() { return t('inspector.look.slider.texture'); }, min: -1, max: 1, step: 0.02 },
  { key: 'sharpen', get label() { return t('inspector.look.slider.sharpen'); }, min: 0, max: 1, step: 0.02 },
  { key: 'dehaze', get label() { return t('inspector.look.slider.dehaze'); }, min: 0, max: 1, step: 0.02 },
  { key: 'denoise', get label() { return t('inspector.look.slider.denoise'); }, min: 0, max: 1, step: 0.02 },
];

export const EFFECT_SLIDERS: LookSliderDef[] = [
  { key: 'vignette', get label() { return t('inspector.look.slider.vignette'); }, min: 0, max: 1, step: 0.02 },
  { key: 'grain', get label() { return t('inspector.look.slider.grain'); }, min: 0, max: 1, step: 0.02 },
  { key: 'glow', get label() { return t('inspector.look.slider.glow'); }, min: 0, max: 1, step: 0.02 },
  { key: 'blur', get label() { return t('inspector.look.slider.blur'); }, min: 0, max: 1, step: 0.02 },
];

const NUMERIC_KEYS: (keyof Look)[] = [...FINE_SLIDERS, ...EFFECT_SLIDERS].map((s) => s.key);

/** The look without the fields that change nothing, so the project file stays small. Null when nothing is left. */
export function tidyLook(look: Look | null | undefined): Look | null {
  if (!look) {
    return null;
  }
  const out: Record<string, unknown> = {};
  for (const [k, v] of Object.entries(look)) {
    if (v === null || v === undefined) {
      continue;
    }
    if (NUMERIC_KEYS.includes(k as keyof Look) && v === 0) {
      continue;
    }
    if (k === 'curve' || k === 'hsl' || k === 'grading' || k === 'masks') {
      const cleaned = k === 'curve' ? cleanCurve(v as never) : k === 'hsl' ? cleanHsl(v as never) : k === 'grading' ? cleanGrading(v as never) : cleanMasks(v as never);
      if (cleaned) {
        out[k] = cleaned;
      }
      continue;
    }
    if (k === 'perspective') {
      const cleaned = tidyPerspective(v as never);
      if (cleaned) {
        out[k] = cleaned;
      }
      continue;
    }
    if (k === 'backgroundBlur') {
      const cleaned = tidyBackdrop(v as never);
      if (cleaned) {
        out[k] = cleaned;
      }
      continue;
    }
    if (k === 'rotate' && (v as number) % 360 === 0) {
      continue;
    }
    if (k === 'straighten' && v === 0) {
      continue;
    }
    if ((k === 'redEye' || k === 'erase' || k === 'spots') && (v as unknown[]).length === 0) {
      continue;
    }
    if (k === 'portrait' && (v as { enabled?: boolean | null }).enabled !== true) {
      continue;
    }
    if (k === 'restore' && v === 'off') {
      continue;
    }
    if (k === 'restoreAmount' && v === 1) {
      continue;
    }
    if (k === 'colorize' && v === false) {
      continue;
    }
    if (k === 'colorizeAmount' && v === 0.8) {
      continue;
    }
    if (k === 'artStyle' && (v === 'none' || v === '')) {
      continue;
    }
    if (k === 'artStyleAmount' && v === 0.85) {
      continue;
    }
    if (k === 'frame' && (v as { style: string }).style === 'none') {
      continue;
    }
    if (k === 'leak' && v === 'none') {
      continue;
    }
    if (k === 'intensity' && v === 1) {
      continue;
    }
    out[k] = v;
  }
  if ('intensity' in out && !('preset' in out)) {
    delete out.intensity;
  }
  if (!('restore' in out)) {
    delete out.restoreAmount;
  }
  if (!('colorize' in out)) {
    delete out.colorizeAmount;
  }
  if (!('fx' in out)) {
    delete out.fxAmount;
  }
  if (!('artStyle' in out)) {
    delete out.artStyleAmount;
  }
  return Object.keys(out).length === 0 ? null : (out as Look);
}

export function patchLook(look: Look | null | undefined, patch: Partial<Look>): Look | null {
  return tidyLook({ ...(look ?? {}), ...patch });
}

/** Look fields that describe one picture (its own faces, pixels or silhouette). A multi-selection edit can clear them but never copies them from one photo to another. */
export const PER_PICTURE_KEYS: (keyof Look)[] = ['spots', 'portrait', 'backgroundBlur', 'redEye', 'erase'];

/** The choices whose strength is the photo's own: another filter keeps the strength the one before had. An effect, a LUT or an art style comes with its strength. */
const OWN_STRENGTH: [keyof Look, keyof Look][] = [
  ['preset', 'intensity'],
  ['leak', 'leakAmount'],
  ['restore', 'restoreAmount'],
  ['colorize', 'colorizeAmount'],
];

const sameValue = (a: unknown, b: unknown): boolean => JSON.stringify(a ?? null) === JSON.stringify(b ?? null);
const isChosen = (v: unknown): boolean => v !== undefined && v !== null && v !== 'none' && v !== 'off';
const isRasterMask = (m: { raster?: unknown }): boolean => !!m.raster;

/**
 * What a multi-selection edit does to one clip: the user's change (the difference between the look the editor started from, `base`, and
 * the one it ended with, `next`) applied on that clip's own look. Per-picture data (spots, portrait, red eyes, erasures, background
 * blur, AI-selection masks) are never copied from the editor's photo; clearing them is passed on.
 *
 * `chosen` is what was pressed, which the others get even if the editor's photo has it already and there is no difference to pass on. A photo that has a
 * filter and gets another keeps its strength (`OWN_STRENGTH`), and one without any takes that of the editor's photo.
 */
export function applyLookChange(own: Look | null | undefined, base: Look | null | undefined, next: Look | null | undefined, chosen: Partial<Look> = {}): Look | null {
  const out: Record<string, unknown> = { ...(own ?? {}) };
  const b = (base ?? {}) as Record<string, unknown>;
  const n = (next ?? {}) as Record<string, unknown>;
  const pressed = new Set(Object.keys(chosen).filter((k) => k !== 'masks'));
  const kept = new Set<string>(OWN_STRENGTH.filter(([choice]) => isChosen(chosen[choice]) && isChosen(own?.[choice])).map(([, strength]) => strength));
  const keys = new Set([...Object.keys(b), ...Object.keys(n), ...pressed]);
  for (const k of keys) {
    if (kept.has(k) || (sameValue(b[k], n[k]) && !pressed.has(k))) {
      continue;
    }
    if (k === 'masks') {
      const incoming = ((n[k] as LocalMask[] | null | undefined) ?? []).filter((m) => !isRasterMask(m));
      const kept = ((out[k] as LocalMask[] | null | undefined) ?? []).filter(isRasterMask);
      const merged = [...incoming, ...kept];
      if (merged.length > 0) {
        out[k] = merged;
      } else {
        delete out[k];
      }
      continue;
    }
    const nullish = n[k] === null || n[k] === undefined;
    if (PER_PICTURE_KEYS.includes(k as keyof Look) && !nullish) {
      continue;
    }
    if (nullish) {
      delete out[k];
    } else {
      out[k] = structuredClone(n[k]);
    }
  }
  return tidyLook(out as Look);
}

export function setClipLooks(project: Project, ids: string[], change: (look: Look | null) => Look | null): Project {
  return ids.reduce((acc, id) => mapClip(acc, id, (c) => ({ ...c, look: change(c.look ?? null) })), project);
}

export function setFilmLook(project: Project, look: Look | null): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  const next: Film = { ...film, look };
  return { ...project, films: [next, ...project.films.slice(1)] };
}

export const hasLook = (look: Look | null | undefined): boolean => tidyLook(look) !== null;

/** Percent text for a slider value: "+40" for signed ranges, "40" otherwise. */
export function sliderText(def: LookSliderDef, value: number): string {
  if (def.key === 'straighten') {
    return `${f.number(value, 1)}°`;
  }
  const v = Math.round(def.key === 'exposure' ? value * 50 : value * 100);
  return def.min < 0 && v > 0 ? `+${v}` : `${v}`;
}
