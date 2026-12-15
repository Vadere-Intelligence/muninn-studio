// «Historial de retoques»: the retouches of a photo as a non-destructive stack. Each step is the part of the look it changed (`params`, a patch
// of `Look`: a key with null takes that setting off); the photo's look is always the fold of the steps that are applied (`position`). The stack is
// saved inside the project (`clip.retouches`, `clip.pair.retouches`), so it is part of the project file; the server keeps it as it is.
//
// The steps are recorded by the session (`recordRetouches`): every edit of the project compares each photo's new look with the fold of its stack
// and writes the difference as a step, so every panel of the inspector feeds the history without knowing about it. A project made before the history
// existed has a look and no stack: its look becomes a first step «Retoques anteriores».
import { FX_BY_ID, PRESET_BY_ID, type Look } from 'muninn-renderer';
import { dataLabel } from './dataLabels';
import { mapClip } from './edit';
import { t } from './i18n';
import { FINE_SLIDERS, EFFECT_SLIDERS, tidyLook } from './look';
import type { Clip, PairSpec, Project } from './types';

export type RetouchKind =
  | 'legacy'
  | 'filter'
  | 'lut'
  | 'adjust'
  | 'curve'
  | 'hsl'
  | 'grading'
  | 'mask'
  | 'effect'
  | 'frame'
  | 'geometry'
  | 'backdrop'
  | 'redEye'
  | 'erase'
  | 'spots'
  | 'portrait'
  | 'upscale'
  | 'restore'
  | 'colorize'
  | 'artStyle'
  | 'reset'
  | 'mixed';

/** One retouch of a photo. */
export interface RetouchStep {
  id: string;
  kind: RetouchKind;
  /** Readable name, in the language the step was made in (the history shows it again in the current language from `kind` and `params`). */
  label: string;
  /** The settings this step changed: a patch of the look (null = the setting was taken off). */
  params: Partial<Record<keyof Look, unknown>>;
  /** When it was made (ISO 8601). */
  at: string;
}

/** The retouch stack of a photo: `steps[0 .. position)` are applied; the rest can be redone. */
export interface RetouchHistory {
  steps: RetouchStep[];
  position: number;
}

/** Most steps kept per photo: past it the two oldest are joined into one «Retoques anteriores». */
export const MAX_STEPS = 60;
/** A second edit of the same settings within this time joins the step before (keyboard nudges, a slider moved twice). */
export const MERGE_MS = 1500;

/** Retouches the server makes on the picture itself: the live preview cannot draw their «before», so their before / after is not offered. */
export const SERVER_KINDS: ReadonlySet<RetouchKind> = new Set(['erase', 'spots', 'portrait', 'upscale', 'restore', 'colorize', 'artStyle']);

const GROUPS: [RetouchKind, (keyof Look)[]][] = [
  ['filter', ['preset', 'intensity']],
  ['lut', ['lut', 'lutIntensity']],
  ['adjust', FINE_SLIDERS.map((s) => s.key)],
  ['curve', ['curve']],
  ['hsl', ['hsl']],
  ['grading', ['grading']],
  ['mask', ['masks']],
  ['effect', [...EFFECT_SLIDERS.map((s) => s.key), 'leak', 'leakAmount', 'fx', 'fxAmount']],
  ['frame', ['frame']],
  ['geometry', ['crop', 'rotate', 'straighten', 'perspective']],
  ['backdrop', ['backgroundBlur']],
  ['redEye', ['redEye']],
  ['erase', ['erase']],
  ['spots', ['spots']],
  ['portrait', ['portrait']],
  ['upscale', ['upscale']],
  ['restore', ['restore', 'restoreAmount']],
  ['colorize', ['colorize', 'colorizeAmount']],
  ['artStyle', ['artStyle', 'artStyleAmount']],
];
const KIND_OF_KEY = new Map<string, RetouchKind>(GROUPS.flatMap(([kind, keys]) => keys.map((k) => [k as string, kind] as [string, RetouchKind])));

/**
 * A value in a form that does not depend on how it was built: object keys sorted and missing values (null, undefined) left out, at every depth.
 * The look of a photo comes back from the server with the properties in the order of its C# record and without the nulls the app writes
 * (`grow: null`); compared as text without this, the same erase or mask looked changed and went into the next step (R1-5).
 */
export function canonical(value: unknown): unknown {
  if (Array.isArray(value)) {
    return value.map(canonical);
  }
  if (value && typeof value === 'object') {
    const out: Record<string, unknown> = {};
    for (const k of Object.keys(value).sort()) {
      const v = (value as Record<string, unknown>)[k];
      if (v !== null && v !== undefined) {
        out[k] = canonical(v);
      }
    }
    return out;
  }
  return value ?? null;
}

const same = (a: unknown, b: unknown): boolean => JSON.stringify(canonical(a)) === JSON.stringify(canonical(b));

let counter = 0;
function newId(): string {
  counter = (counter + 1) % 1_000_000;
  return `r${Date.now().toString(36)}${counter.toString(36)}`;
}

/** Applies a patch to a look. */
export function applyPatch(look: Look | null | undefined, params: RetouchStep['params']): Look | null {
  const out: Record<string, unknown> = { ...(look ?? {}) };
  for (const [k, v] of Object.entries(params)) {
    if (v === null || v === undefined) {
      delete out[k];
    } else {
      out[k] = structuredClone(v);
    }
  }
  return tidyLook(out as Look);
}

/** The look after the first `count` steps (all of them when absent). */
export function foldSteps(steps: readonly RetouchStep[], count = steps.length): Look | null {
  let look: Look | null = null;
  for (const s of steps.slice(0, Math.max(0, count))) {
    look = applyPatch(look, s.params);
  }
  return look;
}

/** The look the stack stands at. */
export const lookAt = (h: RetouchHistory): Look | null => foldSteps(h.steps, h.position);

/** What changed from `from` to `to`, as a patch (empty when they are the same). */
export function diffLooks(from: Look | null | undefined, to: Look | null | undefined): RetouchStep['params'] {
  const a = (tidyLook(from) ?? {}) as Record<string, unknown>;
  const b = (tidyLook(to) ?? {}) as Record<string, unknown>;
  const out: Record<string, unknown> = {};
  for (const k of new Set([...Object.keys(a), ...Object.keys(b)])) {
    if (!same(a[k], b[k])) {
      out[k] = b[k] === undefined ? null : structuredClone(b[k]);
    }
  }
  return out as RetouchStep['params'];
}

export const sameLook = (a: Look | null | undefined, b: Look | null | undefined): boolean => Object.keys(diffLooks(a, b)).length === 0;

/** What kind of retouch a patch is: the group of its settings, `reset` when it takes everything off, `mixed` when it touches several groups. */
export function kindOf(params: RetouchStep['params'], before: Look | null): RetouchKind {
  const keys = Object.keys(params);
  if (keys.length > 0 && before && keys.every((k) => params[k as keyof Look] === null) && applyPatch(before, params) === null && Object.keys(before).length > 1) {
    return 'reset';
  }
  const kinds = new Set(keys.map((k) => KIND_OF_KEY.get(k) ?? 'mixed'));
  return kinds.size === 1 ? [...kinds][0]! : 'mixed';
}

function signed(v: number): string {
  const p = Math.round(v * 100);
  return p > 0 ? `+${p}` : `${p}`;
}

/** The readable name of a step in the current language. */
export function stepLabel(step: Pick<RetouchStep, 'kind' | 'params'>): string {
  const p = step.params as Record<string, unknown>;
  const keys = Object.keys(p);
  switch (step.kind) {
    case 'legacy':
      return t('inspector.history.kind.legacy');
    case 'reset':
      return t('inspector.history.kind.reset');
    case 'filter': {
      const id = p.preset as string | null | undefined;
      if ('preset' in p) {
        if (!id || id === 'none') {
          return t('inspector.history.kind.filterOff');
        }
        return t('inspector.history.kind.filterNamed', { name: dataLabel('preset', id, PRESET_BY_ID.get(id)?.label ?? id) });
      }
      return t('inspector.history.kind.filterAmount');
    }
    case 'adjust': {
      const def = FINE_SLIDERS.find((s) => s.key === keys[0]);
      const v = p[keys[0] ?? ''];
      if (keys.length === 1 && def) {
        return typeof v === 'number' ? `${def.label} ${signed(v)}` : t('inspector.history.kind.adjustOff', { name: def.label });
      }
      return t('inspector.history.kind.adjust', { count: keys.length });
    }
    case 'effect': {
      const fx = p.fx as string | null | undefined;
      if ('fx' in p && fx && fx !== 'none') {
        return t('inspector.history.kind.effectNamed', { name: dataLabel('effect', fx, FX_BY_ID.get(fx)?.label ?? fx) });
      }
      const def = EFFECT_SLIDERS.find((s) => s.key === keys[0]);
      if (keys.length === 1 && def) {
        return def.label;
      }
      return t('inspector.history.kind.effect');
    }
    default:
      return t(`inspector.history.kind.${step.kind}` as 'inspector.history.kind.curve');
  }
}

function makeStep(params: RetouchStep['params'], before: Look | null, now: number, kind?: RetouchKind): RetouchStep {
  const k = kind ?? kindOf(params, before);
  return { id: newId(), kind: k, label: stepLabel({ kind: k, params }), params, at: new Date(now).toISOString() };
}

/** The stack a photo starts from: its own, or for a photo retouched before the history existed, one step «Retoques anteriores» with its look. */
export function historyOf(look: Look | null | undefined, retouches: RetouchHistory | null | undefined, now = Date.now()): RetouchHistory {
  if (retouches && Array.isArray(retouches.steps)) {
    const position = Math.max(0, Math.min(retouches.steps.length, Math.round(retouches.position ?? retouches.steps.length)));
    return { steps: retouches.steps, position };
  }
  const own = tidyLook(look);
  if (!own) {
    return { steps: [], position: 0 };
  }
  // a fixed id and no time: the same photo gives the same step every time it is read (nobody knows when those retouches were made)
  return { steps: [{ ...makeStep(own as RetouchStep['params'], null, now, 'legacy'), id: 'legacy', at: '' }], position: 1 };
}

/** Keeps the stack under `MAX_STEPS` by joining its oldest steps into one «Retoques anteriores». */
function capped(h: RetouchHistory): RetouchHistory {
  if (h.steps.length <= MAX_STEPS) {
    return h;
  }
  // joining n steps into one makes the stack n - 1 shorter; only applied steps are joined (the ones to redo stay as they are)
  const joined = Math.min(h.steps.length - MAX_STEPS + 1, h.position);
  if (joined < 2) {
    return h;
  }
  const base = (foldSteps(h.steps, joined) ?? {}) as RetouchStep['params'];
  const first = makeStep(base, null, Date.parse(h.steps[joined - 1]!.at) || Date.now(), 'legacy');
  return { steps: [first, ...h.steps.slice(joined)], position: h.position - joined + 1 };
}

/**
 * The stack after the photo's look became `look`. Nothing changes when the look is what the stack stands at. Otherwise the steps that could be
 * redone are dropped and the difference becomes a new step, or joins the last one when it changed the same settings a moment ago.
 */
export function recordLook(h: RetouchHistory, look: Look | null | undefined, now = Date.now()): RetouchHistory {
  const current = lookAt(h);
  const params = diffLooks(current, look);
  if (Object.keys(params).length === 0) {
    return h;
  }
  const kept = h.steps.slice(0, h.position);
  const last = kept[kept.length - 1];
  if (last && last.kind !== 'legacy' && now - Date.parse(last.at) < MERGE_MS && h.position === h.steps.length) {
    const base = foldSteps(kept, kept.length - 1);
    const joined = diffLooks(base, look);
    const sameKeys = Object.keys(joined).length === Object.keys(last.params).length && Object.keys(last.params).every((k) => k in joined);
    if (sameKeys) {
      const step = { ...makeStep(joined, base, now), id: last.id };
      return { steps: [...kept.slice(0, -1), step], position: kept.length };
    }
    if (Object.keys(joined).length === 0) {
      // back where the step started: the step goes away
      return { steps: kept.slice(0, -1), position: kept.length - 1 };
    }
  }
  return capped({ steps: [...kept, makeStep(params, current, now)], position: kept.length + 1 });
}

/** Goes to a point of the stack: `position` steps applied (0 = the photo as it came). Returns the stack and the look to give the photo. */
export function jumpTo(h: RetouchHistory, position: number): { history: RetouchHistory; look: Look | null } {
  const p = Math.max(0, Math.min(h.steps.length, position));
  const history = { steps: h.steps, position: p };
  return { history, look: lookAt(history) };
}

export const undoStep = (h: RetouchHistory): { history: RetouchHistory; look: Look | null } => jumpTo(h, h.position - 1);
export const redoStep = (h: RetouchHistory): { history: RetouchHistory; look: Look | null } => jumpTo(h, h.position + 1);

/** Takes one step out of the stack; the later steps stay (a setting only that step changed goes back to what the steps before it said). */
export function removeStep(h: RetouchHistory, id: string): { history: RetouchHistory; look: Look | null } {
  const index = h.steps.findIndex((s) => s.id === id);
  if (index < 0) {
    return { history: h, look: lookAt(h) };
  }
  const steps = h.steps.filter((s) => s.id !== id);
  const history = { steps, position: index < h.position ? h.position - 1 : h.position };
  return { history, look: lookAt(history) };
}

/** The look before a step and after it (everything before it applied, then the step itself), for its before / after. */
export function beforeAfter(h: RetouchHistory, id: string): { before: Look | null; after: Look | null } | null {
  const index = h.steps.findIndex((s) => s.id === id);
  if (index < 0) {
    return null;
  }
  return { before: foldSteps(h.steps, index), after: foldSteps(h.steps, index + 1) };
}

/** The stack as it is stored: null when there is nothing in it. */
const stored = (h: RetouchHistory): RetouchHistory | null => (h.steps.length === 0 ? null : h);

type Slot = { look?: Look | null; retouches?: RetouchHistory | null };

function recordSlot<T extends Slot>(prev: Slot | null | undefined, next: T, now: number): T {
  if (prev && next.look === prev.look && next.retouches === prev.retouches) {
    return next;
  }
  // The stack the photo had: its own, or one built from the look it had before this edit (a project from before the history).
  const base = next.retouches ?? (prev ? historyOf(prev.look, prev.retouches, now) : historyOf(null, null, now));
  if (sameLook(lookAt(base), next.look)) {
    if (next.retouches || base.steps.length === 0 || (prev && sameLook(prev.look, next.look) && !prev.retouches)) {
      return next;
    }
    return { ...next, retouches: stored(base) };
  }
  return { ...next, retouches: stored(recordLook(base, next.look, now)) };
}

/** The project after an edit, with the retouch stack of every photo whose look the edit changed brought up to date. */
export function recordRetouches(prev: Project, next: Project, now = Date.now()): Project {
  if (prev === next) {
    return next;
  }
  const nf = next.films[0];
  const pf = prev.films[0];
  if (!nf || !pf || nf.tracks.visual === pf.tracks.visual) {
    return next;
  }
  const before = new Map(pf.tracks.visual.map((c) => [c.id, c]));
  let changed = false;
  const visual = nf.tracks.visual.map((c) => {
    const old = before.get(c.id);
    if (old === c || (c.kind !== 'photo' && c.kind !== 'video')) {
      return c;
    }
    let out: Clip = recordSlot(old, c, now);
    if (out.pair) {
      const pair: PairSpec = recordSlot(old?.pair?.source === out.pair.source ? old.pair : null, out.pair, now);
      if (pair !== out.pair) {
        out = { ...out, pair };
      }
    }
    if (out !== c) {
      changed = true;
    }
    return out;
  });
  if (!changed) {
    return next;
  }
  return { ...next, films: [{ ...nf, tracks: { ...nf.tracks, visual } }, ...next.films.slice(1)] };
}

/** Puts a photo (a scene id, or the right photo of a diptych) at a point of its stack: its look and its stack change together. */
export function setRetouches(project: Project, sceneId: string, result: { history: RetouchHistory; look: Look | null }): Project {
  return mapClip(project, sceneId, (c) => ({ ...c, look: result.look, retouches: stored(result.history) }));
}
