// The rules of the layers for an agent (stickers, pictures, videos, particles and blurs over the film) and of the collages. Each calls the functions of
// `OverlayPanel`, `BlurPanel`, `ParticlePanel` and `CollagePanel`; which control belongs to which kind of layer is also as those panels show them.
import { COLLAGE_TEMPLATES, PARTICLE_STYLES, particleSpecOf, STICKER_CATALOG, type CollageSpec, type ParticleSpec } from 'muninn-renderer';
import { patchCollage, withTemplate } from '@/lib/collage';
import { dataLabel } from '@/lib/dataLabels';
import { holdLength, visibleSeconds } from '@/lib/edit';
import { addOverlay, anchorTo, asLogo, blurShape, fadeFrom, fadeSide, fileName, keyChoice, overlayLabel, overlays, overlayStartSeconds, particlesOf, patchMotion, patchOverlay, removeColour, removeOverlay, reorderOverlay, shapeOf, splitPlacement, splitSlotOf, startMovement, wholeFilm, wholeScene, type SplitSlot } from '@/lib/overlay';
import { describeTrack } from '@/lib/track';
import type { Clip, Film, OverlayItem, Project } from '@/lib/types';
import { compact, filmOf, hostOf, isInFilm, layerOf, requireSeen, sceneOf, short, startsOf, withoutScene } from './common';
import { RuleError, type Read, type Rule } from './rule';

const NONE = { kind: 'none' } as const;

interface LayerArgs {
  size?: number;
  x?: number;
  y?: number;
  rotation?: number;
  opacity?: number;
  split?: SplitSlot;
  shape?: string;
  whiteBorder?: boolean;
  shadow?: number;
  corners?: number;
  fit?: OverlayItem['fit'];
  zoom?: number;
  feather?: number;
  fadeSide?: boolean;
  fadeAngle?: number;
  fadeFrom?: number;
  blend?: OverlayItem['blend'];
  removeColor?: string;
  colorTolerance?: number;
  colorSoftness?: number;
  colorSpill?: number;
  logo?: boolean;
  volume?: number;
  audioTrack?: 'original' | 'effects';
  blurStyle?: 'soft' | 'mosaic';
  strength?: number;
  particles?: { style?: string; density?: number; speed?: number; size?: number; color?: string; reshuffle?: boolean };
  in?: string;
  inSeconds?: number;
  out?: string;
  outSeconds?: number;
  idle?: string;
  moveTo?: { x?: number; y?: number; size?: number; rotation?: number };
  still?: boolean;
  scene?: string;
  start?: number;
  at?: number;
  seconds?: number;
  wholeFilm?: boolean;
  wholeScene?: boolean;
}

const TIMES = ['scene', 'start', 'at', 'seconds', 'wholeFilm', 'wholeScene'] as const;
const PLACE = ['size', 'x', 'y', 'rotation'] as const;
const MOVES = ['opacity', 'shadow', 'blend', 'in', 'inSeconds', 'out', 'outSeconds', 'moveTo', 'still'] as const;
const PICTURE = ['split', 'shape', 'whiteBorder', 'corners', 'fit', 'zoom', 'feather', 'fadeSide', 'fadeAngle', 'fadeFrom', 'removeColor', 'colorTolerance', 'colorSoftness', 'colorSpill', 'logo'] as const;

/** The controls each panel has. */
const CONTROLS: Record<OverlayItem['kind'], readonly (keyof LayerArgs)[]> = {
  sticker: [...TIMES, ...PLACE, ...MOVES, 'idle'],
  photo: [...TIMES, ...PLACE, ...MOVES, ...PICTURE],
  video: [...TIMES, ...PLACE, ...MOVES, ...PICTURE, 'volume', 'audioTrack'],
  blur: [...TIMES, ...PLACE, 'shape', 'feather', 'blurStyle', 'strength'],
  particles: [...TIMES, 'particles'],
};

const BLUR_SHAPES = ['none', 'rounded', 'circle'];

const snake = (name: string): string => name.replace(/[A-Z]/g, (c) => `_${c.toLowerCase()}`);

function requireControls(item: OverlayItem, a: LayerArgs): void {
  const all = new Set(Object.values(CONTROLS).flat());
  const odd = [...all].filter((k) => a[k] !== undefined && !CONTROLS[item.kind].includes(k));
  if (odd.length > 0) {
    throw new RuleError('not-for-this-layer', { kind: item.kind, fields: odd.map(snake).join(', ') });
  }
  if (item.kind === 'blur' && a.shape !== undefined && !BLUR_SHAPES.includes(a.shape)) {
    throw new RuleError('unknown-choice', { value: a.shape, what: `shape (blur: ${BLUR_SHAPES.join(', ')})` });
  }
  if ((a.volume !== undefined || a.audioTrack !== undefined) && !item.hasAudio) {
    throw new RuleError('no-layer-sound', { layer: item.id });
  }
  if (item.track?.keyframes.length && (a.x !== undefined || a.y !== undefined || a.split !== undefined || a.logo)) {
    throw new RuleError('follows-something', { item: item.id });
  }
}

/** Everything the panel would write, one control after another. */
function changed(project: Project, id: string, a: LayerArgs, starts: Map<string, number>, filmSeconds: number): Project {
  let next = project;
  const item = (): OverlayItem => layerOf(filmOf(next), id);
  const put = (change: Partial<OverlayItem>): void => {
    next = patchOverlay(next, id, change);
  };
  const needs = (there: boolean, field: string, first: string): void => {
    if (!there) {
      throw new RuleError('nothing-to-adjust', { field, first });
    }
  };
  requireControls(item(), a);
  // the ready settings first, so that what is given with them is seen
  if (a.logo) {
    put(asLogo(item(), filmSeconds));
  }
  if (a.split !== undefined) {
    put(splitPlacement(a.split, next.output));
  }
  if (a.shape !== undefined) {
    put(item().kind === 'blur' ? blurShape(item(), a.shape) : shapeOf(item(), a.shape));
  }
  if (a.removeColor !== undefined) {
    put(removeColour(item(), a.removeColor));
  }
  const key = compact({ tolerance: a.colorTolerance, softness: a.colorSoftness, spill: a.colorSpill });
  if (Object.keys(key).length > 0) {
    needs(item().key.mode !== 'none', Object.keys(key).map((k) => `color_${k}`).join(', '), 'remove_color');
    needs(a.colorSpill === undefined || item().key.mode === 'chroma', 'color_spill', 'remove_color: green or blue');
    put({ key: { ...item().key, ...key } });
  }
  put(compact({ width: a.size, x: a.x, y: a.y, rotation: a.rotation, opacity: a.opacity, shadow: a.shadow, fit: a.fit, zoom: a.zoom, blend: a.blend, volume: a.volume, audioTrack: a.audioTrack, strength: a.strength, border: a.whiteBorder === undefined ? undefined : a.whiteBorder ? 0.005 : 0 }) as Partial<OverlayItem>);
  if (a.corners !== undefined) {
    needs(item().mask.shape === 'none', 'corners', 'shape: none');
    put({ radius: a.corners });
  }
  if (a.feather !== undefined) {
    put({ mask: { ...item().mask, feather: a.feather } });
  }
  if (a.fadeSide !== undefined && a.fadeSide !== !!item().mask.gradient) {
    put(fadeSide(item(), a.fadeSide));
  }
  if (a.fadeAngle !== undefined || a.fadeFrom !== undefined) {
    needs(!!item().mask.gradient, a.fadeAngle !== undefined ? 'fade_angle' : 'fade_from', 'fade_side');
    if (a.fadeAngle !== undefined) {
      put({ mask: { ...item().mask, gradient: { ...item().mask.gradient!, angle: a.fadeAngle } } });
    }
    if (a.fadeFrom !== undefined) {
      put(fadeFrom(item(), a.fadeFrom));
    }
  }
  if (a.blurStyle !== undefined) {
    put({ source: a.blurStyle === 'mosaic' ? 'blur:mosaic' : 'blur:soft' });
  }
  if (a.particles) {
    put(particlesChanged(item(), a.particles));
  }
  const animation = compact({ in: a.in, inSeconds: a.inSeconds, out: a.out, outSeconds: a.outSeconds, emphasis: a.idle });
  if (Object.keys(animation).length > 0) {
    put({ animation: { ...item().animation, ...animation } });
  }
  if (a.moveTo && a.still) {
    throw new RuleError('one-of', { fields: 'move_to, still' });
  }
  if (a.moveTo) {
    if (!item().motion) {
      put(startMovement(item()));
    }
    put({ motion: patchMotion(item(), compact({ x: a.moveTo.x, y: a.moveTo.y, width: a.moveTo.size, rotation: a.moveTo.rotation })) });
  }
  if (a.still && item().motion) {
    put({ motion: null });
  }
  return timed(next, id, a, starts, filmSeconds);
}

function particlesChanged(item: OverlayItem, a: NonNullable<LayerArgs['particles']>): Partial<OverlayItem> {
  let spec: ParticleSpec = particleSpecOf(item.source, item.particles);
  let source = item.source;
  if (a.style !== undefined && a.style !== spec.style) {
    const style = PARTICLE_STYLES.find((s) => s.id === a.style);
    if (!style) {
      throw new RuleError('unknown-choice', { value: a.style, what: 'particles.style' });
    }
    const other = particlesOf(spec, style);
    spec = other.particles!;
    source = other.source!;
  }
  spec = { ...spec, ...compact({ density: a.density, speed: a.speed, size: a.size }), ...(a.color === undefined ? {} : { color: a.color === 'none' ? null : a.color }), ...(a.reshuffle ? { seed: spec.seed + 1 } : {}) };
  return { particles: spec, source };
}

/** When it is seen: on a scene, which it moves with, or at a moment of the film. */
function timed(project: Project, id: string, a: LayerArgs, starts: Map<string, number>, filmSeconds: number): Project {
  let next = project;
  const item = (): OverlayItem => layerOf(filmOf(next), id);
  const put = (change: Partial<OverlayItem>): void => {
    next = patchOverlay(next, id, change);
  };
  if ([a.wholeFilm || undefined, a.wholeScene || undefined, a.at, a.start].filter((x) => x !== undefined).length > 1 || (a.scene !== undefined && (a.wholeFilm || a.at !== undefined)) || (a.seconds !== undefined && (a.wholeFilm || a.wholeScene))) {
    throw new RuleError('one-of', { fields: 'start, at, whole_scene, whole_film' });
  }
  if (a.wholeFilm) {
    put(wholeFilm(filmSeconds));
  }
  if (a.at !== undefined) {
    put({ ...(item().anchor === 'clip' ? anchorTo(item(), 'time', starts) : { anchor: 'time' as const, clipId: null }), start: a.at });
  }
  if (a.scene !== undefined) {
    put({ anchor: 'clip', clipId: hostOf(filmOf(next), a.scene), start: a.start ?? 0 });
  }
  if (a.start !== undefined || a.wholeScene) {
    if (item().anchor !== 'clip' || !item().clipId) {
      throw new RuleError('not-on-a-scene', { item: id });
    }
    put(a.wholeScene ? wholeScene(filmOf(next), item().clipId!) : { start: a.start! });
  }
  if (a.seconds !== undefined) {
    put({ duration: a.seconds });
  }
  return next;
}

const add: Rule = (project, args) => {
  const a = args as unknown as LayerArgs & { item: OverlayItem };
  const film = filmOf(project);
  // a blur is for the whole of its scene unless something else is said (as `createOverlay` does)
  const item = a.item.role === 'blur' && a.item.clipId && a.start === undefined && a.seconds === undefined ? { ...a.item, ...wholeScene(film, a.item.clipId) } : a.item;
  requireSeen(null, item, startsOf(args), args.filmSeconds as number);
  // the engine has put it where and when it was asked for
  const { scene: _scene, start: _start, at: _at, item: _item, ...rest } = a;
  return { project: changed(addOverlay(project, item), item.id, rest, startsOf(args), args.filmSeconds as number), step: NONE };
};

const set: Rule = (project, args) => {
  const before = layerOf(filmOf(project), args.layer);
  const next = changed(project, before.id, args as LayerArgs, startsOf(args), args.filmSeconds as number);
  requireSeen(before, layerOf(filmOf(next), before.id), startsOf(args), args.filmSeconds as number);
  return { project: JSON.stringify(overlays(filmOf(next))) === JSON.stringify(overlays(filmOf(project))) ? project : next, step: NONE };
};

const order: Rule = (project, args) => {
  const id = layerOf(filmOf(project), args.layer).id;
  const direction = args.to === 'front' || args.to === 'forward' ? 1 : -1;
  const steps = args.to === 'front' || args.to === 'back' ? overlays(filmOf(project)).length : 1;
  const place = (p: Project): number => overlays(filmOf(p)).findIndex((o) => o.id === id);
  let next = project;
  for (let i = 0; i < steps; i++) {
    next = reorderOverlay(next, id, direction);
  }
  return { project: place(next) === place(project) ? project : next, step: NONE };
};

const remove: Rule = (project, args) => ({ project: [...new Set(args.layers as string[])].map((id) => layerOf(filmOf(project), id).id).reduce(removeOverlay, project), step: NONE });

/** One blur for each person found; the one they were looked for with goes. */
const blurFaces: Rule = (project, args) => {
  const start = args.instead === undefined ? project : removeOverlay(project, layerOf(filmOf(project), args.instead).id);
  return { project: (args.items as OverlayItem[]).reduce(addOverlay, start), step: NONE };
};

function collageScene(film: Film, id: unknown): Clip & { collage: CollageSpec } {
  const clip = sceneOf(film, id);
  if (!clip.collage) {
    throw new RuleError('collage-only', { scene: clip.id });
  }
  return clip as Clip & { collage: CollageSpec };
}

const setCollage: Rule = (project, args) => {
  const clip = collageScene(filmOf(project), args.scene);
  const { template, background, seconds, automaticSeconds, corners } = args as { template?: string; background?: string; seconds?: number; automaticSeconds?: boolean; corners?: number };
  if (template !== undefined && !COLLAGE_TEMPLATES.some((x) => x.id === template)) {
    throw new RuleError('unknown-choice', { value: template, what: 'template' });
  }
  const change: Partial<CollageSpec> = {
    ...(template === undefined || template === clip.collage.template ? {} : withTemplate(clip.collage, template)),
    ...compact({ gap: args.gap as number, radius: corners, motion: args.motion as number, stagger: args.stagger as number, entrance: args.entrance as string, background: background === undefined ? undefined : BACKGROUNDS[background as keyof typeof BACKGROUNDS] }),
  };
  const same = JSON.stringify({ ...clip.collage, ...change }) === JSON.stringify(clip.collage);
  const next = same ? project : patchCollage(project, clip.id, change);
  if (seconds !== undefined && automaticSeconds) {
    throw new RuleError('one-of', { fields: 'seconds, automatic_seconds' });
  }
  if (seconds === undefined && !automaticSeconds) {
    return { project: next, step: NONE };
  }
  return { project: holdLength(next, clip.id, seconds ?? null), step: { kind: 'update', options: { durations: { [clip.id]: seconds ?? null } } } };
};

const BACKGROUNDS = { blur: 'blur', dark: '#101418', light: '#f4f1ea' } as const;

export const LAYER_RULES: Readonly<Record<string, Rule>> = {
  'layer.add': add,
  'layer.set': set,
  'layer.order': order,
  'layer.remove': remove,
  'layer.blur_faces': blurFaces,
  'layer.collage_set': setCollage,
};

// ---- reading ----

const options: Read = () => ({
  stickers: STICKER_CATALOG.map((s) => ({ id: s.id, name: dataLabel('sticker', s.id, s.name), group: dataLabel('stickerGroup', s.group, s.group) })),
  particles: PARTICLE_STYLES.map((s) => ({ id: s.id, name: dataLabel('particle', s.id, s.label), density: s.density })),
  collages: COLLAGE_TEMPLATES.map((c) => ({ id: c.id, name: dataLabel('collage', c.id, c.name), photos: c.count })),
});

function described(o: OverlayItem, index: number, film: Film, args: Record<string, unknown>, output: Project['output']): Record<string, unknown> {
  const picture = o.kind === 'photo' || o.kind === 'video';
  const at = overlayStartSeconds(o, film, startsOf(args), args.filmSeconds as number);
  const from = { photo: null, video: null, sticker: STICKER_CATALOG.find((s) => `sticker:${s.id}` === o.source)?.id, blur: null, particles: null }[o.kind];
  const spec = o.kind === 'particles' ? particleSpecOf(o.source, o.particles) : null;
  return compact({
    layer: o.id,
    kind: o.kind,
    name: overlayLabel(o),
    // 1 is the one at the back
    height: index + 1,
    file: picture ? fileName(o.source) : null,
    sticker: from,
    logo: o.role === 'logo' || null,
    scene: o.anchor === 'clip' ? o.clipId : null,
    start: o.anchor === 'clip' ? short(o.start, 2) : null,
    atFilmSecond: at === null ? null : short(at, 2),
    seconds: short(o.duration, 2),
    size: spec ? null : short(o.width),
    x: spec ? null : short(o.x),
    y: spec ? null : short(o.y),
    rotation: spec ? null : o.rotation,
    opacity: spec ? null : o.opacity,
    split: picture ? splitSlotOf(o, output) : null,
    shape: picture || o.kind === 'blur' ? o.mask.shape : null,
    whiteBorder: picture ? o.border > 0 : null,
    shadow: picture || o.kind === 'sticker' ? o.shadow : null,
    corners: picture ? o.radius : null,
    fit: picture ? o.fit : null,
    zoom: picture ? o.zoom : null,
    feather: picture || o.kind === 'blur' ? o.mask.feather : null,
    fadeAngle: o.mask.gradient?.angle,
    fadeFrom: o.mask.gradient?.from,
    blend: picture || o.kind === 'sticker' ? o.blend : null,
    removeColor: picture ? keyChoice(o) : null,
    colorTolerance: picture && o.key.mode !== 'none' ? o.key.tolerance : null,
    colorSoftness: picture && o.key.mode !== 'none' ? o.key.softness : null,
    colorSpill: picture && o.key.mode === 'chroma' ? o.key.spill : null,
    hasSound: o.kind === 'video' ? !!o.hasAudio : null,
    volume: o.hasAudio ? (o.volume ?? 1) : null,
    audioTrack: o.hasAudio ? (o.audioTrack ?? 'original') : null,
    blurStyle: o.kind === 'blur' ? (o.source === 'blur:mosaic' ? 'mosaic' : 'soft') : null,
    strength: o.kind === 'blur' ? o.strength : null,
    particles: spec && compact({ style: spec.style, density: spec.density, speed: spec.speed, size: spec.size, color: spec.color }),
    in: spec ? null : o.animation.in,
    inSeconds: spec ? null : o.animation.inSeconds,
    out: spec ? null : o.animation.out,
    outSeconds: spec ? null : o.animation.outSeconds,
    idle: o.kind === 'sticker' ? o.animation.emphasis : null,
    moveTo: o.motion && compact({ x: o.motion.x, y: o.motion.y, size: o.motion.width, rotation: o.motion.rotation }),
    follows: o.track?.keyframes.length ? { scene: o.track.clipId, how: describeTrack(o.track) } : null,
  });
}

const view: Read = (project, args) => {
  const film = filmOf(project);
  return {
    layers: overlays(film).flatMap((o, i) => (isInFilm(film, o) ? [described(o, i, film, args, project!.output)] : [])),
    ofScenesTakenOut: withoutScene(film, overlays(film)),
    collages: film.tracks.visual.flatMap((c, i) =>
      c.collage
        ? [
            {
              scene: c.id,
              template: c.collage.template,
              files: c.collage.cells.map((x) => fileName(x.source)),
              gap: c.collage.gap,
              corners: c.collage.radius,
              background: Object.entries(BACKGROUNDS).find(([, v]) => v === c.collage!.background)?.[0] ?? c.collage.background,
              entrance: c.collage.entrance,
              stagger: c.collage.stagger,
              motion: c.collage.motion,
              seconds: short(visibleSeconds(film, i), 2),
              lengthHeld: c.durationLocked ?? false,
            },
          ]
        : [],
    ),
  };
};

export const LAYER_READS: Readonly<Record<string, Read>> = {
  'layer.options': options,
  'layer.view': view,
};
