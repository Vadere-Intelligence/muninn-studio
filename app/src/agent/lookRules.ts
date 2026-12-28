// The rules of the photo editor for the agent: filters, light, colour, local adjustments, crop, retouching and their history. Each one is the function a control
// of the «Aspecto» panel calls, with the numbers the agent sends instead of a slider or a brush.
import {
  BAND_IDS,
  CURVE_PRESETS,
  FRAMES,
  FX_BY_ID,
  FX_LIST,
  LEAKS,
  MAX_MASKS,
  PRESETS,
  type EraseOp,
  type LeakStyle,
  type LocalAdjust,
  type LocalMask,
  type Look,
  type LookFrameStyle,
  type MaskKind,
  type RedEyeSpot,
  type RestoreMode,
} from 'muninn-renderer';
import { chooseStyle, styleAmountPatch } from '@/lib/artStyle';
import { backdropPatch, backdropValues, enableBackdrop, subjectRasterFrom } from '@/lib/backdrop';
import { dataLabel } from '@/lib/dataLabels';
import { canAddMask, extendStroke, MASK_SLIDERS, newMask, removeMask, setHslValue, setMaskAdjust, setWheel, smartMask, startStroke, updateMask, withCurveChannel, type CurveChannel, type GradeZone } from '@/lib/develop';
import { buildOp, type EraseSelection, type Quality } from '@/lib/erase';
import { patchLook, setClipLooks, setFilmLook, EFFECT_SLIDERS, FINE_SLIDERS } from '@/lib/look';
import { aspectCrop, chooseColorize, chooseEffect, chooseFilter, chooseFrame, chooseLeak, chooseRestore, chooseUpscale, clearLook, CROP_RATIOS, cropOrWhole, removeLut, turnedAspect, turnPicture, WHOLE_PICTURE, type LookScope } from '@/lib/lookChoices';
import { availableParts, copySettings, pasteSettings, type PastePart } from '@/lib/pasteSettings';
import { autoPatch, perspectivePatch, type PerspectiveEstimate } from '@/lib/perspective';
import { markAt, MAX_SPOTS as MAX_RED_EYES, type EyeCandidate } from '@/lib/redEye';
import { addSpot, DEFAULT_FEATHER, DEFAULT_RADIUS, makeSpot, MAX_SPOTS, portraitPatch, toggleFaceChoice, type FaceBox, type Point, type SpotKind } from '@/lib/retouch';
import { canonical, historyOf, jumpTo, removeStep, setRetouches, stepLabel } from '@/lib/retouchHistory';
import type { Clip, Film, Project, Rect } from '@/lib/types';
import { compact, filmOf, itemAt, sceneOf, sceneOfKind, short } from './common';
import { RuleError, type Read, type Rule, type RuleResult } from './rule';

const NONE = { kind: 'none' } as const;

const FINE_KEYS = FINE_SLIDERS.map((s) => s.key);
const EFFECT_KEYS = EFFECT_SLIDERS.map((s) => s.key);

// ---- look.set ----

/** What goes back to nothing, by the group of the panel it is in (its «Restablecer» button). */
const RESETS: Record<string, (look: Look | null) => Partial<Look>> = {
  all: clearLook,
  filter: () => ({ preset: null, intensity: null }),
  light: () => Object.fromEntries(FINE_KEYS.map((k) => [k, null])),
  curve: () => ({ curve: null }),
  mixer: () => ({ hsl: null }),
  wheels: () => ({ grading: null }),
  masks: () => ({ masks: null }),
  effects: () => ({ ...Object.fromEntries(EFFECT_KEYS.map((k) => [k, null])), leak: null, leakAmount: null }),
  'image-effect': () => ({ fx: null, fxAmount: null }),
  frame: () => ({ frame: null }),
  lut: () => ({ lut: null, lutIntensity: null }),
  crop: () => WHOLE_PICTURE,
  'red-eye': () => ({ redEye: null }),
  erase: () => ({ erase: null }),
  retouch: () => ({ spots: null }),
  portrait: () => ({ portrait: null }),
  backdrop: () => ({ backgroundBlur: null }),
  upscale: () => ({ upscale: null }),
  restore: () => ({ restore: null, restoreAmount: null }),
  colorize: () => ({ colorize: null, colorizeAmount: null }),
  'art-style': () => ({ artStyle: null, artStyleAmount: null }),
};

/** The groups of `reset` that only a photo has. */
const PHOTO_RESETS = ['masks', 'crop', 'red-eye', 'erase', 'retouch', 'portrait', 'backdrop', 'upscale', 'restore', 'colorize', 'art-style'];

const TURNS = { right: 90, half: 180, left: 270 } as const;

interface HueSatLum {
  hue?: number;
  saturation?: number;
  luminance?: number;
}

/** The arguments of `look.set`, apart from the sliders, which have the names of the look. */
interface LookArgs {
  reset?: string[];
  filter?: string;
  intensity?: number;
  leak?: string;
  leakAmount?: number;
  imageEffect?: string;
  imageEffectAmount?: number;
  frame?: { style?: string; color?: string; size?: number };
  lutIntensity?: number;
  removeLut?: boolean;
  curve?: Partial<Record<CurveChannel, Point[]>>;
  mixer?: Record<string, HueSatLum>;
  wheels?: Partial<Record<GradeZone, HueSatLum>> & { blending?: number; balance?: number };
  turn?: keyof typeof TURNS;
  straighten?: number;
  perspective?: { vertical?: number; horizontal?: number; distortion?: number };
  crop?: Rect;
  cropRatio?: string;
  upscale?: 'auto' | 'on' | 'off';
  restore?: RestoreMode;
  restoreAmount?: number;
  colorize?: boolean;
  colorizeAmount?: number;
  artStyle?: string;
  artStyleAmount?: number;
}

/** What only a photo of the film has: the look of the whole film and that of a video are light, colour and effects. */
const PHOTO_ARGS: (keyof LookArgs)[] = ['turn', 'straighten', 'perspective', 'crop', 'cropRatio', 'upscale', 'restore', 'restoreAmount', 'colorize', 'colorizeAmount', 'artStyle', 'artStyleAmount'];

function known(id: string, ids: readonly string[], what: 'filter' | 'leak' | 'image_effect' | 'frame' | 'curve'): string {
  if (!ids.includes(id)) {
    throw new RuleError('unknown-choice', { value: id, what });
  }
  return id;
}

function aspectOf(clip: Clip | null): number {
  return clip && clip.sourceWidth > 0 ? clip.sourceWidth / clip.sourceHeight : 4 / 3;
}

/** The steps of the panel, one after another: each control sees the look the one before left. */
function applyArgs(own: Look | null, a: LookArgs, sliders: Record<string, unknown>, scope: LookScope, clip: Clip | null): Look | null {
  let look = own;
  const commit = (patch: Partial<Look>): void => {
    look = patchLook(look, patch);
  };
  for (const group of a.reset ?? []) {
    commit(RESETS[group]!(look));
  }
  if (a.filter !== undefined) {
    commit(chooseFilter(look, a.filter === 'none' ? null : known(a.filter, PRESETS.map((p) => p.id), 'filter'), scope));
  }
  if (a.intensity !== undefined) {
    if (!look?.preset || look.preset === 'none') {
      throw new RuleError('nothing-to-adjust', { field: 'intensity', first: 'filter' });
    }
    commit({ intensity: a.intensity });
  }
  commit(sliders as Partial<Look>);
  for (const [channel, points] of Object.entries(a.curve ?? {})) {
    commit({ curve: withCurveChannel(look?.curve, channel as CurveChannel, points) });
  }
  for (const [band, values] of Object.entries(a.mixer ?? {})) {
    for (const [prop, value] of [['h', values.hue], ['s', values.saturation], ['l', values.luminance]] as const) {
      if (value !== undefined) {
        commit({ hsl: setHslValue(look?.hsl, band as (typeof BAND_IDS)[number], prop, value) });
      }
    }
  }
  if (a.wheels) {
    const { blending, balance, ...zones } = a.wheels;
    for (const [zone, wheel] of Object.entries(zones)) {
      commit({ grading: setWheel(look?.grading, zone as GradeZone, compact({ hue: wheel.hue, sat: wheel.saturation, lum: wheel.luminance })) });
    }
    if (blending !== undefined || balance !== undefined) {
      commit({ grading: { ...(look?.grading ?? {}), ...compact({ blending, balance }) } });
    }
  }
  if (a.leak !== undefined) {
    commit(chooseLeak(look, a.leak === 'none' ? null : (known(a.leak, LEAKS.map((l) => l.id), 'leak') as LeakStyle), scope));
  }
  if (a.leakAmount !== undefined) {
    if (!look?.leak || look.leak === 'none') {
      throw new RuleError('nothing-to-adjust', { field: 'leak_amount', first: 'leak' });
    }
    commit({ leakAmount: a.leakAmount });
  }
  if (a.imageEffect !== undefined) {
    // the server has checked the ones the person imported: only it knows them
    const mine = a.imageEffect.startsWith('user:');
    const id = a.imageEffect === 'none' || mine ? a.imageEffect : known(a.imageEffect, FX_LIST.map((x) => x.id), 'image_effect');
    commit(chooseEffect(id === 'none' ? null : { id, amount: FX_BY_ID.get(id)?.amount ?? 1 }, scope));
  }
  if (a.imageEffectAmount !== undefined) {
    if (!look?.fx || look.fx === 'none') {
      throw new RuleError('nothing-to-adjust', { field: 'image_effect_amount', first: 'image_effect' });
    }
    commit({ fxAmount: a.imageEffectAmount });
  }
  if (a.frame) {
    if (a.frame.style !== undefined) {
      commit(chooseFrame(look, known(a.frame.style, FRAMES.map((x) => x.id), 'frame') as LookFrameStyle));
    }
    if (a.frame.color !== undefined || a.frame.size !== undefined) {
      if (!look?.frame) {
        throw new RuleError('nothing-to-adjust', { field: 'frame', first: 'frame.style' });
      }
      commit({ frame: { ...look.frame, ...compact({ color: a.frame.color, size: a.frame.size }) } });
    }
  }
  if (a.removeLut) {
    commit(removeLut(scope));
  }
  if (a.lutIntensity !== undefined) {
    if (!look?.lut) {
      throw new RuleError('nothing-to-adjust', { field: 'lut_intensity', first: 'look.import_lut' });
    }
    commit({ lutIntensity: a.lutIntensity });
  }
  if (a.turn !== undefined) {
    commit(turnPicture(look, TURNS[a.turn]));
  }
  if (a.straighten !== undefined) {
    commit({ straighten: a.straighten });
  }
  if (a.perspective) {
    commit({ perspective: perspectivePatch(look?.perspective, a.perspective) });
  }
  if (a.cropRatio !== undefined) {
    const ratio = CROP_RATIOS.find((r) => r.label === a.cropRatio)!;
    commit({ crop: aspectCrop(ratio.value, turnedAspect(look, aspectOf(clip))) });
  }
  if (a.crop) {
    if (a.crop.x + a.crop.w > 1.0001 || a.crop.y + a.crop.h > 1.0001) {
      throw new RuleError('outside-picture', { what: 'crop' });
    }
    commit({ crop: cropOrWhole(a.crop) });
  }
  if (a.restore !== undefined) {
    commit(chooseRestore(look, a.restore));
  }
  if (a.restoreAmount !== undefined) {
    if (!look?.restore) {
      throw new RuleError('nothing-to-adjust', { field: 'restore_amount', first: 'restore' });
    }
    commit({ restoreAmount: a.restoreAmount });
  }
  if (a.colorize !== undefined) {
    commit(chooseColorize(look, a.colorize));
  }
  if (a.colorizeAmount !== undefined) {
    if (!look?.colorize) {
      throw new RuleError('nothing-to-adjust', { field: 'colorize_amount', first: 'colorize' });
    }
    commit({ colorizeAmount: a.colorizeAmount });
  }
  if (a.artStyle !== undefined) {
    commit(chooseStyle(a.artStyle === 'none' ? null : a.artStyle));
  }
  if (a.artStyleAmount !== undefined) {
    if (!look?.artStyle) {
      throw new RuleError('nothing-to-adjust', { field: 'art_style_amount', first: 'art_style' });
    }
    commit(styleAmountPatch(a.artStyleAmount));
  }
  if (a.upscale !== undefined) {
    commit(chooseUpscale(a.upscale));
  }
  return look;
}

/** The scenes a look goes to, or null for the look of the whole film. */
function lookTargets(film: Film, args: Record<string, unknown>, photoOnly: string[]): string[] | null {
  const scenes = [...new Set((args.scenes as string[] | undefined) ?? [])];
  if ((scenes.length > 0) === (args.wholeFilm === true)) {
    throw new RuleError('scenes-or-film');
  }
  if (args.wholeFilm === true) {
    if (photoOnly.length > 0) {
      throw new RuleError('not-for-the-film', { fields: photoOnly.join(', ') });
    }
    return null;
  }
  for (const id of scenes) {
    const clip = sceneOfKind(film, id, 'photo', 'video');
    if (clip.kind === 'video' && photoOnly.length > 0) {
      throw new RuleError('not-for-a-video', { fields: photoOnly.join(', '), scene: clip.id });
    }
  }
  return scenes;
}

const snake = (name: string): string => name.replace(/[A-Z]/g, (c) => `_${c.toLowerCase()}`);

const setLook: Rule = (project, args) => {
  const film = filmOf(project);
  const a = args as LookArgs & Record<string, unknown>;
  const photoOnly = [...PHOTO_ARGS.filter((k) => a[k] !== undefined), ...(a.reset ?? []).filter((g) => PHOTO_RESETS.includes(g)).map((g) => `reset ${g}`)].map(snake);
  const ids = lookTargets(film, args, photoOnly);
  const sliders = Object.fromEntries([...FINE_KEYS, ...EFFECT_KEYS].filter((k) => args[k] !== undefined).map((k) => [k, args[k]]));
  if (!ids) {
    return { project: setFilmLook(project, applyArgs(film.look ?? null, a, sliders, 'film', null)), step: NONE };
  }
  return changeLooks(project, ids, (own, clip) => applyArgs(own, a, sliders, 'clip', clip));
};

/** Each scene keeps the rest of its own look: only what was asked for reaches it, as when several photos are edited at once. */
function changeLooks(project: Project, ids: string[], change: (own: Look | null, clip: Clip) => Look | null): RuleResult {
  const film = filmOf(project);
  return { project: ids.reduce((acc, id) => setClipLooks(acc, [id], (own) => change(own, sceneOf(film, id))), project), step: NONE };
}

/** One photo: every rule below works on its picture. */
function changePhoto(project: Project, scene: unknown, change: (look: Look | null, clip: Clip) => Partial<Look>): RuleResult {
  const clip = sceneOfKind(filmOf(project), scene, 'photo');
  return { project: setClipLooks(project, [clip.id], (own) => patchLook(own, change(own, clip))), step: NONE };
}

// ---- LUT, perspective ----

/** A `.cube` the engine has taken in, as the import button leaves it. */
const importedLut: Rule = (project, args) => {
  const ids = lookTargets(filmOf(project), args, []);
  const patch: Partial<Look> = { lut: args.lut as string, lutIntensity: null };
  const own = (look: Look | null): Look | null => {
    const next = patchLook(look, patch);
    return args.intensity === undefined ? next : patchLook(next, { lutIntensity: args.intensity as number });
  };
  return { project: ids ? setClipLooks(project, ids, own) : setFilmLook(project, own(filmOf(project).look ?? null)), step: NONE };
};

/** «Automático» of the perspective, with what the engine measured in each photo. A photo with nothing to put straight stays as it is. */
const straightened: Rule = (project, args) => {
  const found = args.estimates as { scene: string; estimate: PerspectiveEstimate }[];
  return {
    project: found.reduce((acc, { scene, estimate }) => {
      const patch = autoPatch(sceneOf(filmOf(acc), scene).look, estimate);
      return patch ? setClipLooks(acc, [scene], (own) => patchLook(own, patch)) : acc;
    }, project),
    step: NONE,
  };
};

// ---- local adjustments ----

interface MaskArgs {
  scene: string;
  mask?: number;
  kind?: MaskKind;
  from?: Point;
  to?: Point;
  center?: Point;
  radius?: { x: number; y: number };
  angle?: number;
  feather?: number;
  invert?: boolean;
  enabled?: boolean;
  adjust?: LocalAdjust;
  strokes?: { points: Point[]; size: number; feather?: number; flow?: number; erase?: boolean }[];
  raster?: { width: number; height: number; data: string };
}

/** What a brush has before it is changed (`MaskPanel`). */
const BRUSH = { size: 0.12, feather: 0.6, flow: 1 };

/** The fields of the shape that belong to each kind of mask. */
const SHAPE_FIELDS: Record<string, (keyof MaskArgs)[]> = { linear: ['from', 'to'], radial: ['center', 'radius', 'angle', 'feather'], brush: ['strokes'] };

function shaped(masks: LocalMask[], id: string, a: MaskArgs): LocalMask[] {
  const kind = masks.find((m) => m.id === id)!.kind;
  const wrong = Object.values(SHAPE_FIELDS).flat().filter((k) => a[k] !== undefined && !(SHAPE_FIELDS[kind] ?? []).includes(k));
  if (wrong.length > 0) {
    throw new RuleError('not-for-this-mask', { fields: wrong.join(', '), kind });
  }
  let next = updateMask(
    masks,
    id,
    compact({ x0: a.from?.x, y0: a.from?.y, x1: a.to?.x, y1: a.to?.y, cx: a.center?.x, cy: a.center?.y, rx: a.radius?.x, ry: a.radius?.y, angle: a.angle, feather: a.feather, invert: a.invert, enabled: a.enabled }),
  );
  for (const s of a.strokes ?? []) {
    // as the brush lays it: the points that add nothing are passed over
    const { points, erase, ...tool } = s;
    next = startStroke(next, id, { ...BRUSH, ...tool, erase: erase === true }, points[0]!);
    next = points.slice(1).reduce((acc, p) => extendStroke(acc, id, p), next);
  }
  return next;
}

const addMask: Rule = (project, args) => {
  const a = args as unknown as MaskArgs;
  return changePhoto(project, a.scene, (look) => {
    const list = look?.masks ?? [];
    if (!canAddMask(list)) {
      throw new RuleError('too-many', { what: 'mask', max: MAX_MASKS });
    }
    const mask = a.raster ? smartMask(a.kind!, list, a.raster) : newMask(a.kind!, list);
    // the panel starts with an adjustment that can be seen; the agent says which one it wants
    const added = a.adjust ? { ...mask, adjust: { ...a.adjust } } : mask;
    if (a.kind === 'brush' && !a.strokes?.length) {
      throw new RuleError('needs-strokes');
    }
    return { masks: shaped([...list, added], mask.id, a) };
  });
};

const setMask: Rule = (project, args) => {
  const a = args as unknown as MaskArgs;
  return changePhoto(project, a.scene, (look) => {
    const { id } = itemAt(look?.masks, a.mask, 'mask');
    const next = shaped(look!.masks!, id, a);
    return { masks: Object.entries(a.adjust ?? {}).reduce((acc, [key, value]) => setMaskAdjust(acc, id, key as keyof LocalAdjust, value as number), next) };
  });
};

const dropMask: Rule = (project, args) => changePhoto(project, args.scene, (look) => ({ masks: removeMask(look?.masks, itemAt(look?.masks, args.mask, 'mask').id) }));

// ---- red eyes, spots, portrait, background, removals ----

const redEyes: Rule = (project, args) =>
  changePhoto(project, args.scene, (look, clip) => {
    const eyes = (args.eyes as EyeCandidate[] | undefined) ?? [];
    const found = (args.found as RedEyeSpot[] | undefined) ?? [];
    const marks = ((args.marks as { x: number; y: number; radius: number }[] | undefined) ?? []).map((m) => markAt(m.x, m.y, aspectOf(clip), m.radius, eyes));
    const all = [...(args.replace === true || args.found ? [] : (look?.redEye ?? [])), ...found, ...marks];
    if (all.length > MAX_RED_EYES) {
      throw new RuleError('too-many', { what: 'mark', max: MAX_RED_EYES });
    }
    return { redEye: all.length > 0 ? all : null };
  });

const addSpots: Rule = (project, args) =>
  changePhoto(project, args.scene, (look, clip) => {
    let spots = look?.spots ?? [];
    for (const s of args.strokes as { kind: SpotKind; points: Point[]; source?: Point; radius?: number; feather?: number; opacity?: number }[]) {
      const spot = makeSpot({ kind: s.kind, radius: s.radius ?? DEFAULT_RADIUS, feather: s.feather ?? DEFAULT_FEATHER, opacity: s.opacity ?? 1 }, s.points, s.source ?? null, aspectOf(clip));
      if (!spot) {
        throw new RuleError('needs-source');
      }
      const next = addSpot(spots, spot);
      if (!next) {
        throw new RuleError('too-many', { what: 'stroke', max: MAX_SPOTS });
      }
      spots = next;
    }
    return { spots };
  });

type Listed = 'spots' | 'erase';

/** The switch and the bin beside each stroke or removal of a photo. */
function changeListed(project: Project, args: Record<string, unknown>, key: Listed, what: 'stroke' | 'removal'): RuleResult {
  return changePhoto(project, args.scene, (look) => {
    const list = (look?.[key] ?? []) as { id: string; enabled?: boolean | null }[];
    const ids = (args.items as number[]).map((n) => itemAt(list, n, what).id);
    const next = args.change === 'remove' ? list.filter((x) => !ids.includes(x.id)) : list.map((x) => (ids.includes(x.id) ? { ...x, enabled: args.change === 'on' ? null : false } : x));
    return { [key]: next.length > 0 ? next : null };
  });
}

const portrait: Rule = (project, args) =>
  changePhoto(project, args.scene, (look) => {
    const { enabled, amount, skin, eyes, teeth } = args as { enabled?: boolean; amount?: number; skin?: number; eyes?: number; teeth?: number };
    let next = portraitPatch(look?.portrait ?? (enabled === undefined ? { enabled: true } : null), compact({ enabled, amount, skin, eyes, teeth }));
    const wanted = args.faces as number[] | undefined;
    if (wanted) {
      const found = args.found as FaceBox[];
      const missing = wanted.find((n) => n > found.length);
      if (missing !== undefined) {
        throw new RuleError('no-face', { face: missing, count: found.length });
      }
      // as when they are clicked one by one: everybody is chosen at first
      next = portraitPatch(next, { faces: null, centers: null });
      for (const face of found.filter((_, i) => !wanted.includes(i + 1))) {
        next = portraitPatch(next, toggleFaceChoice(next, found, face));
      }
    }
    return { portrait: next };
  });

const backdrop: Rule = (project, args) =>
  changePhoto(project, args.scene, (look) => {
    const current = look?.backgroundBlur ?? null;
    const sliders = compact({ amount: args.amount as number | undefined, softness: args.softness as number | undefined, bloom: args.bloom as number | undefined });
    if (args.enabled === false) {
      return { backgroundBlur: backdropPatch(current, { enabled: false }) };
    }
    const raster = current?.raster ?? subjectRasterFrom(look?.masks) ?? (args.raster as LocalMask['raster']);
    return { backgroundBlur: backdropPatch(enableBackdrop(current, raster!), sliders) };
  });

/** A removal, with the selection the engine has made of it (its mask). */
const eraseObject: Rule = (project, args) =>
  changePhoto(project, args.scene, (look) => {
    const op = buildOp(args.selection as EraseSelection, args.mask as { width: number; height: number; mask: string }, args.grow as number, args.quality as Quality, args.seed as number);
    return { erase: [...(look?.erase ?? []), op] };
  });

// ---- what the engine worked out by itself, copying, the history ----

/** A film the engine gives back changed (automatic light, matched tones...), as the editor takes it: with its step in the history of each photo. */
const adopt: Rule = (project, args) => ({ project: JSON.stringify(canonical(args.view)) === JSON.stringify(canonical(project)) ? project : (args.view as Project), step: NONE });

const paste: Rule = (project, args) => {
  const film = filmOf(project);
  const snapshot = copySettings(sceneOfKind(film, args.from, 'photo', 'video'));
  const usable = availableParts(snapshot);
  const parts = (args.parts as PastePart[] | undefined) ?? usable;
  const useless = parts.filter((p) => !usable.includes(p));
  if (useless.length > 0) {
    throw new RuleError('nothing-to-copy', { parts: useless.join(', '), has: usable.join(', ') });
  }
  const to = (args.to as string[]).map((id) => sceneOfKind(film, id, 'photo', 'video').id);
  const result = pasteSettings(project, to, snapshot, parts);
  return { project: result.changed > 0 ? result.project : project, step: parts.includes('transition') ? { kind: 'update' } : NONE };
};

const history: Rule = (project, args) => {
  const clip = sceneOfKind(filmOf(project), args.scene, 'photo', 'video');
  const own = historyOf(clip.look, clip.retouches);
  const { goTo, remove } = args as { goTo?: number; remove?: number };
  if ((goTo === undefined) === (remove === undefined)) {
    throw new RuleError('one-of', { fields: 'go_to, remove' });
  }
  const step = goTo ?? remove!;
  if (step > own.steps.length || (remove !== undefined && step < 1)) {
    throw new RuleError('no-step', { step, count: own.steps.length });
  }
  return { project: setRetouches(project, clip.id, goTo !== undefined ? jumpTo(own, goTo) : removeStep(own, own.steps[remove! - 1]!.id)), step: NONE };
};

export const LOOK_RULES: Readonly<Record<string, Rule>> = {
  'look.set': setLook,
  'look.import_lut': importedLut,
  'look.straighten_auto': straightened,
  'look.mask_add': addMask,
  'look.mask_set': setMask,
  'look.mask_remove': dropMask,
  'look.red_eye': redEyes,
  'look.retouch_add': addSpots,
  'look.retouch_change': (project, args) => changeListed(project, args, 'spots', 'stroke'),
  'look.portrait': portrait,
  'look.background_blur': backdrop,
  'look.erase': eraseObject,
  'look.erase_change': (project, args) => changeListed(project, args, 'erase', 'removal'),
  'look.adopt': adopt,
  'look.paste': paste,
  'look.history': history,
};

// ---- reading ----

/** Every value `look.set` takes by name, with the name the person sees. */
const options: Read = () => ({
  filters: PRESETS.map((p) => ({ id: p.id, name: dataLabel('preset', p.id, p.label) })),
  leaks: LEAKS.map((l) => ({ id: l.id, name: dataLabel('flare', l.id, l.label) })),
  frames: FRAMES.map((x) => ({ id: x.id, name: dataLabel('frame', x.id, x.label) })),
  imageEffects: FX_LIST.map((x) => ({ id: x.id, name: dataLabel('effect', x.id, x.label), family: dataLabel('effectFamily', x.family, x.family), amount: x.amount })),
  curves: CURVE_PRESETS.map((c) => ({ id: c.id, name: dataLabel('curvePreset', c.id, c.label), points: c.master })),
  cropRatios: CROP_RATIOS.map((r) => r.label),
  maskAdjustments: MASK_SLIDERS.map(({ key, min, max }) => ({ name: key, min, max })),
});

const fileName = (path: string): string => path.split(/[\\/]/).pop() ?? path;

/** A look in the names of `look.set`. The selections of the AI are thousands of characters: only that they are there is told. */
function described(look: Look | null | undefined): Record<string, unknown> | null {
  if (!look) {
    return null;
  }
  const wheels = look.grading && Object.fromEntries(Object.entries(look.grading).map(([k, v]) => [k, v && typeof v === 'object' ? compact({ hue: v.hue, saturation: v.sat, luminance: v.lum }) : v]));
  return compact({
    ...Object.fromEntries([...FINE_KEYS, ...EFFECT_KEYS].map((k) => [k, look[k]])),
    filter: look.preset,
    intensity: look.intensity,
    lut: look.lut === '' ? 'none' : look.lut ? fileName(look.lut) : null,
    lutIntensity: look.lutIntensity,
    curve: look.curve,
    mixer: look.hsl && Object.fromEntries(Object.entries(look.hsl).map(([k, v]) => [k, compact({ hue: v?.h, saturation: v?.s, luminance: v?.l })])),
    wheels,
    leak: look.leak,
    leakAmount: look.leakAmount,
    imageEffect: look.fx,
    imageEffectAmount: look.fxAmount,
    frame: look.frame && compact({ ...look.frame }),
    crop: look.crop && compact({ x: short(look.crop.x), y: short(look.crop.y), w: short(look.crop.w), h: short(look.crop.h) }),
    rotate: look.rotate,
    straighten: look.straighten,
    perspective: look.perspective,
    upscale: look.upscale,
    restore: look.restore,
    restoreAmount: look.restoreAmount,
    colorize: look.colorize,
    colorizeAmount: look.colorizeAmount,
    artStyle: look.artStyle,
    artStyleAmount: look.artStyleAmount,
    masks: look.masks?.map((m, i) =>
      compact({
        mask: i + 1,
        kind: m.kind,
        enabled: m.enabled === false ? false : null,
        invert: m.invert || null,
        from: m.kind === 'linear' ? { x: m.x0, y: m.y0 } : null,
        to: m.kind === 'linear' ? { x: m.x1, y: m.y1 } : null,
        center: m.kind === 'radial' ? { x: m.cx, y: m.cy } : null,
        radius: m.kind === 'radial' ? { x: m.rx, y: m.ry } : null,
        angle: m.kind === 'radial' ? m.angle : null,
        feather: m.kind === 'radial' ? m.feather : null,
        strokes: m.kind === 'brush' ? (m.strokes?.length ?? 0) : null,
        adjust: m.adjust,
      }),
    ),
    redEye: look.redEye?.map((s) => ({ x: short(s.x), y: short(s.y), radius: short(s.r, 4) })),
    strokes: look.spots?.map((s, i) => compact({ stroke: i + 1, kind: s.kind, enabled: s.enabled === false ? false : null, at: s.points[0], points: s.points.length, radius: s.radius, source: s.source })),
    removals: look.erase?.map((e: EraseOp, i) => compact({ removal: i + 1, enabled: e.enabled === false ? false : null, box: e.box, at: e.points?.[0] && { x: e.points[0].x, y: e.points[0].y }, quality: e.quality ?? 'standard' })),
    portrait: look.portrait && compact({ enabled: look.portrait.enabled, amount: look.portrait.amount, skin: look.portrait.skin, eyes: look.portrait.eyes, teeth: look.portrait.teeth, chosenFacesAt: look.portrait.centers, chosenFaces: look.portrait.centers ? null : look.portrait.faces?.map((n) => n + 1) }),
    backgroundBlur: look.backgroundBlur?.enabled ? backdropValues(look.backgroundBlur) : null,
  });
}

const view: Read = (project, args) => {
  const film = filmOf(project);
  if (args.scene === undefined) {
    return { film: described(film.look) ?? {} };
  }
  const clip = sceneOfKind(film, args.scene, 'photo', 'video');
  const own = historyOf(clip.look, clip.retouches);
  return {
    scene: clip.id,
    kind: clip.kind,
    width: clip.sourceWidth,
    height: clip.sourceHeight,
    look: described(clip.look) ?? {},
    film: described(film.look) ?? {},
    history: { applied: own.position, steps: own.steps.map((s, i) => ({ step: i + 1, what: stepLabel(s), at: s.at || null })) },
    canCopy: availableParts(copySettings(clip)),
  };
};

/** The looks of a photo before and after all of it, or one step of its history, for a picture of both. */
const compared: Read = (project, args) => {
  const film = filmOf(project);
  const clip = sceneOfKind(film, args.scene, 'photo', 'video');
  if (args.step === undefined) {
    // as when «Antes» is held: no look at all, not even that of the film
    const bare = setFilmLook(setClipLooks(project!, [clip.id], () => null), null);
    return { before: bare, after: project };
  }
  const own = historyOf(clip.look, clip.retouches);
  const step = args.step as number;
  if (step < 1 || step > own.steps.length) {
    throw new RuleError('no-step', { step, count: own.steps.length });
  }
  return { before: setRetouches(project!, clip.id, jumpTo(own, step - 1)), after: setRetouches(project!, clip.id, jumpTo(own, step)) };
};

export const LOOK_READS: Readonly<Record<string, Read>> = {
  'look.options': options,
  'look.view': view,
  'look.compared': compared,
};
