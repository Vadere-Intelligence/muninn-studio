import type { Look } from 'muninn-renderer';
import { cleanCurve, cleanGrading, cleanHsl, cleanMasks } from './develop';
import { mapClip } from './edit';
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
  { key: 'exposure', label: 'Luz', min: -2, max: 2, step: 0.05 },
  { key: 'brightness', label: 'Brillo', min: -1, max: 1, step: 0.02 },
  { key: 'contrast', label: 'Contraste', min: -1, max: 1, step: 0.02 },
  { key: 'highlights', label: 'Luces altas', min: -1, max: 1, step: 0.02 },
  { key: 'shadows', label: 'Sombras', min: -1, max: 1, step: 0.02 },
  { key: 'saturation', label: 'Color', min: -1, max: 1, step: 0.02 },
  { key: 'vibrance', label: 'Viveza', min: -1, max: 1, step: 0.02 },
  { key: 'warmth', label: 'Calidez', min: -1, max: 1, step: 0.02 },
  { key: 'tint', label: 'Matiz', min: -1, max: 1, step: 0.02 },
  { key: 'clarity', label: 'Claridad', min: -1, max: 1, step: 0.02 },
  { key: 'texture', label: 'Textura', min: -1, max: 1, step: 0.02 },
  { key: 'sharpen', label: 'Nitidez', min: 0, max: 1, step: 0.02 },
  { key: 'dehaze', label: 'Quitar bruma', min: 0, max: 1, step: 0.02 },
  { key: 'denoise', label: 'Suavizar ruido', min: 0, max: 1, step: 0.02 },
];

export const EFFECT_SLIDERS: LookSliderDef[] = [
  { key: 'vignette', label: 'Viñeta', min: 0, max: 1, step: 0.02 },
  { key: 'grain', label: 'Grano', min: 0, max: 1, step: 0.02 },
  { key: 'glow', label: 'Resplandor', min: 0, max: 1, step: 0.02 },
  { key: 'blur', label: 'Desenfoque', min: 0, max: 1, step: 0.02 },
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
    if (k === 'rotate' && (v as number) % 360 === 0) {
      continue;
    }
    if (k === 'straighten' && v === 0) {
      continue;
    }
    if ((k === 'redEye' || k === 'erase') && (v as unknown[]).length === 0) {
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
    return `${value.toFixed(1).replace('.', ',')}°`;
  }
  const v = Math.round(def.key === 'exposure' ? value * 50 : value * 100);
  return def.min < 0 && v > 0 ? `+${v}` : `${v}`;
}
