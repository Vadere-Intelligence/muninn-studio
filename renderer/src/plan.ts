// Types of the render plan produced by Muninn.Core (src/Muninn.Core/Timeline/RenderPlan.cs).
// The renderer has no montage logic: it only plays this plan.

import type { CustomShader } from './customShaders.js';
import type { ParticleSpec } from './particles.js';
import type { Look, PlanLut } from './look.js';
import { cameraPathAt } from './kenburns.js';
import type { TrackPoint, TrackSpec } from './track.js';
import type { PlanFaceBlur, PlanReframe } from './faceBlur.js';

export type ClipKind = 'photo' | 'video' | 'map' | 'collage';
export type FitMode = 'cover' | 'contain-blur';
export type Easing = 'linear' | 'ease-in-out' | 'ease-in' | 'ease-out' | 'ease-out-cubic' | 'ease-out-back';

export interface Rect {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface KenBurns {
  from: Rect;
  to: Rect;
  easing: Easing;
  /** Waypoints between `from` and `to`, evenly spaced in time. */
  via?: Rect[] | null;
  /** Timing of the points, parallel to `from, via..., to`: the pause on each and the speed of the stretch that arrives at it. Absent = the old equal split. */
  timing?: KenBurnsStop[] | null;
}

export interface KenBurnsStop {
  /** Seconds the camera rests on this point. */
  hold?: number;
  /** Speed of the stretch that arrives at this point: 0.5 slow, 1 normal, 2 fast. */
  speed?: number;
}

export interface PlanClip {
  id: string;
  kind: ClipKind;
  asset: string;
  assetWidth: number;
  assetHeight: number;
  startFrame: number;
  frames: number;
  fit: FitMode;
  kenBurns?: KenBurns | null;
  /** Opening slide: `asset` is only its backdrop (empty = plain dark), blurred and darkened; this is the text drawn on top. */
  intro?: PlanIntro | null;
  /** Map clips (`kind` = 'map'): `asset` is empty and the renderer draws the travel map from bundled offline data. */
  map?: MapSpec | null;
  /** Collage clips (`kind` = 'collage'): `asset` is empty; the renderer lays the photos out from the template. */
  collage?: PlanCollage | null;
  /** Corner inset with the position along the GPX track. */
  miniMap?: PlanMiniMap | null;
  /** The clip's own look (colour, filter, vignette, frame, crop, ...). The film-wide look is `RenderPlan.look`. */
  look?: Look | null;
  /** 360 degree photos shown as a projection: a tiny planet, or a tiny planet that opens into a normal view. */
  planet?: 'planet' | 'unfold' | null;
  /** Faces to hide: tracked ellipses in the picture of `asset` (applied by the picture shader). */
  faceBlur?: PlanFaceBlur | null;
  /** Where the cover crop sits as the scene plays (follows the subject). */
  reframe?: PlanReframe | null;
  /** A motion photo that plays its clip: the clip at the start of the scene, then (motion-still) the still photo in `asset`. */
  motion?: PlanMotion | null;
  /** A diptych: the scene's own photo (`asset`, `kenBurns`, `look`...) fills the left half of the frame and this is the photo of the right half. */
  pair?: PlanPair | null;
  /** A «Foto en 3D»: the camera moves a little and the foreground moves against the background. `asset` is the photo; the depth map and the background behind the foreground are here. */
  depth3d?: PlanDepth3d | null;
  /** The part of a very big photo that the scene enlarges, sharper than `asset` (see `photoSource.ts`). Absent: `asset` has all the pixels the frame needs. */
  detail?: PhotoDetail | null;
}

/** A part of the photo of a scene with more pixels than `asset`, which is the same photo, whole and reduced. Everything placed on the photo keeps counting on the whole of it. */
export interface PhotoDetail {
  /** Empty: the whole photo is enough from `fromFrame` on. */
  asset: string;
  width: number;
  height: number;
  /** Where the part sits: 0..1 of the whole upright photo, from its top-left corner. */
  region: Rect;
  /** Size of the whole photo the picture is computed for, in pixels (at least that of `asset`). */
  photoWidth: number;
  photoHeight: number;
  /** First frame of the scene this part is for (absent: 0), and the part that takes over from its own first frame. A camera that closes in needs several, each sharper and smaller. */
  fromFrame?: number;
  next?: PhotoDetail | null;
}

/** The baked layers of a 3D photo (see `depth3d.ts`): depth image R = depth (near is bright), G = depth of the background layer, B = foreground opacity; background image RGBA. */
export interface PlanDepth3d {
  depth: string;
  depthWidth: number;
  depthHeight: number;
  background: string;
  backgroundWidth: number;
  backgroundHeight: number;
  /** 0..1: how far the camera travels (1 = 6 % of the frame's width between the nearest and the farthest thing). */
  amount?: number;
  motion?: 'orbit' | 'slide' | 'dolly' | string;
}

/** The right half of a diptych, and where both halves sit in the frame (pixels of the plan's own size). */
export interface PlanPair {
  asset: string;
  assetWidth: number;
  assetHeight: number;
  fit: FitMode;
  kenBurns?: KenBurns | null;
  look?: Look | null;
  faceBlur?: PlanFaceBlur | null;
  reframe?: PlanReframe | null;
  detail?: PhotoDetail | null;
  leftWidth: number;
  rightWidth: number;
  gutter: number;
}

/** Suffix of the id of the right photo of a diptych (it is drawn like a scene of its own: textures, looks and camera follow that id). */
export const PAIR_SUFFIX = '#pair';

/** The right photo of a diptych as a scene of its own: same time span, its own picture, framing, look, faces and reframe. */
export function pairClip(clip: PlanClip): PlanClip {
  const p = clip.pair;
  if (!p) {
    return clip;
  }
  return {
    id: clip.id + PAIR_SUFFIX,
    kind: 'photo',
    asset: p.asset,
    assetWidth: p.assetWidth,
    assetHeight: p.assetHeight,
    startFrame: clip.startFrame,
    frames: clip.frames,
    fit: p.fit,
    kenBurns: p.kenBurns ?? null,
    look: p.look ?? null,
    faceBlur: p.faceBlur ?? null,
    reframe: p.reframe ?? null,
    detail: p.detail ?? null,
  };
}

/** The two halves of a diptych as regions of a frame of the given height (pixels, origin bottom-left). */
export function pairRegions(p: Pick<PlanPair, 'leftWidth' | 'rightWidth' | 'gutter'>, height: number): { left: { x: number; y: number; w: number; h: number }; right: { x: number; y: number; w: number; h: number } } {
  return { left: { x: 0, y: 0, w: p.leftWidth, h: height }, right: { x: p.leftWidth + p.gutter, y: 0, w: p.rightWidth, h: height } };
}

/** The clip of a motion photo: a normalised video of exactly `frames` frames, drawn from the first frame of the scene. */
export interface PlanMotion {
  /** `motion`: the clip is the scene (the last frame is held if the scene is longer). `motion-still`: the clip, then the still photo. */
  mode: 'motion' | 'motion-still';
  asset: string;
  assetWidth: number;
  assetHeight: number;
  /** Frames the clip is on screen, from the first frame of the scene. */
  frames: number;
  /** Frames at the end of the clip over which it blends into the still (`motion-still` only). */
  blend?: number;
  /** The file the clip comes from (with its sound) and where the played part starts in it: the mixer's, not the renderer's. */
  source?: string | null;
  in?: number;
}

/** Suffix of the id of the clip of a motion photo (it is drawn like a video scene of its own: textures, decoding and release follow that id). */
export const MOTION_SUFFIX = '~m';

/** The id of the scene a layer belongs to (the clip of a motion photo shares the looks and the camera of its scene). */
export function sceneIdOf(id: string): string {
  return id.endsWith(MOTION_SUFFIX) ? id.slice(0, -MOTION_SUFFIX.length) : id;
}

/** The clip of a motion photo as a video scene (same framing, look, faces and inset as the photo; no camera move). */
export function motionVideoClip(clip: PlanClip): PlanClip {
  const m = clip.motion;
  if (!m) {
    return clip;
  }
  return {
    ...clip,
    id: clip.id + MOTION_SUFFIX,
    kind: 'video',
    asset: m.asset,
    assetWidth: m.assetWidth,
    assetHeight: m.assetHeight,
    frames: m.mode === 'motion' ? clip.frames : m.frames,
    kenBurns: null,
    planet: null,
    motion: null,
  };
}

/** The still photo of a `motion-still` scene as a scene of its own: it starts when the clip ends, so its camera move runs over the time that is left. */
export function motionStillClip(clip: PlanClip): PlanClip {
  const m = clip.motion;
  if (!m || m.mode !== 'motion-still') {
    return clip;
  }
  return { ...clip, startFrame: clip.startFrame + m.frames, frames: Math.max(1, clip.frames - m.frames), motion: null };
}

export interface MapStop {
  id: string;
  label: string;
  lat: number;
  lon: number;
  photos?: number;
  showLabel?: boolean;
}

export type MapStyle = 'classic' | 'dark' | 'vintage';
export type MapTransport = 'car' | 'plane' | 'walk' | 'train' | 'boat' | 'dot' | 'van' | 'motorbike' | 'motorhome' | 'bike' | 'bus' | 'helicopter' | 'classic' | 'suv' | 'cruise';

export interface MapSpec {
  stops: MapStop[];
  style: MapStyle;
  transport: MapTransport;
  title?: string | null;
  online?: boolean;
  auto?: boolean;
  /** Colour of the vehicle (`#rrggbb`); absent = the style's own. */
  color?: string | null;
  /** Vehicle of each leg (stop i to i + 1); a missing or empty entry uses `transport`. */
  vehicles?: (string | null)[] | null;
  /** A real track (GPX) simplified to a few hundred points `[lat, lon]`: the route follows it instead of straight curves. */
  track?: [number, number][] | null;
}

export type MiniMapCorner = 'tl' | 'tr' | 'bl' | 'br';

/** Corner inset on a photo or video that shows where on the track it was taken. */
export interface PlanMiniMap {
  corner: MiniMapCorner;
  style: MapStyle;
  color?: string | null;
  transport: MapTransport;
  /** The track `[lat, lon]`. */
  track: [number, number][];
  /** Position at the start and at the end of the clip, `[lat, lon]` (a photo has both the same). */
  from: [number, number];
  to: [number, number];
}

export interface CollageSpec {
  template: string;
  cells: { source: string; sourceWidth: number; sourceHeight: number; focusX: number; focusY: number }[];
  gap: number;
  radius: number;
  background: string;
  entrance: string;
  stagger: number;
  motion: number;
}

export interface PlanCollage {
  spec: CollageSpec;
  cells: { asset: string; assetWidth: number; assetHeight: number }[];
}

export type OverlayKind = 'photo' | 'video' | 'sticker' | 'blur' | 'particles';
export type OverlayBlend = 'normal' | 'multiply' | 'screen' | 'overlay';

export interface OverlayMask {
  shape: string;
  feather: number;
  gradient?: { angle: number; from: number; to: number } | null;
}

export interface OverlayKey {
  mode: string;
  color: string;
  tolerance: number;
  softness: number;
  spill: number;
  invert: boolean;
}

export interface OverlayMotion {
  x?: number | null;
  y?: number | null;
  width?: number | null;
  rotation?: number | null;
  opacity?: number | null;
  easing: Easing;
}

export interface OverlayAnimation {
  in: string;
  inSeconds: number;
  out: string;
  outSeconds: number;
  emphasis: string;
}

/** Mirror of `OverlayItem` in Muninn.Core (src/Muninn.Core/Model/Overlay.cs). */
export interface OverlayItem {
  id: string;
  kind: OverlayKind;
  source: string;
  sourceWidth: number;
  sourceHeight: number;
  in: number;
  hdr: boolean;
  anchor: 'clip' | 'time' | 'end';
  clipId?: string | null;
  start: number;
  duration: number;
  x: number;
  y: number;
  width: number;
  aspect: number;
  rotation: number;
  opacity: number;
  fit: 'cover' | 'contain';
  focusX: number;
  focusY: number;
  zoom: number;
  /** Blur overlays (`source` is `blur:soft` or `blur:mosaic`): how much is hidden, 0..1. */
  strength?: number;
  /** Particle overlays (`source` is `particles:<style>`): what falls, rises or floats over the whole frame. */
  particles?: ParticleSpec | null;
  radius: number;
  mask: OverlayMask;
  border: number;
  borderColor: string;
  shadow: number;
  key: OverlayKey;
  blend: OverlayBlend;
  motion?: OverlayMotion | null;
  animation: OverlayAnimation;
  role?: string | null;
  /** Video overlays: the source has sound. */
  hasAudio?: boolean;
  /** Volume of the overlay's own sound (0 = muted). */
  volume?: number;
  /** Track the sound joins: `original` (default) or `effects`. */
  audioTrack?: 'original' | 'effects';
  /** Follows an object of a video scene. */
  track?: TrackSpec | null;
  /** Baked from `track` by the server, per frame of the item. */
  path?: TrackPoint[] | null;
}

export interface PlanOverlay {
  id: string;
  startFrame: number;
  frames: number;
  asset: string;
  assetWidth: number;
  assetHeight: number;
  item: OverlayItem;
}

export interface ActiveOverlay {
  overlay: PlanOverlay;
  /** Seconds into the overlay. */
  t: number;
  /** Overlay length in seconds. */
  duration: number;
  /** Frame inside the overlay (for video overlays). */
  localFrame: number;
}

export type TextAlign = 'left' | 'center' | 'right';

export interface TextSecondary {
  size: number;
  weight: number;
  color?: string | null;
  font?: string | null;
  uppercase?: boolean | null;
  tracking?: number | null;
  italic?: boolean | null;
}

export interface TextAnimation {
  in: string;
  inSeconds: number;
  out: string;
  outSeconds: number;
  emphasis: string;
  easing: Easing;
}

/** Mirror of `TextItem` in Muninn.Core (src/Muninn.Core/Model/Text.cs). */
export interface TextItem {
  id: string;
  text: string;
  anchor: 'clip' | 'time' | 'end';
  clipId?: string | null;
  start: number;
  duration: number;
  font: string;
  weight: number;
  italic: boolean;
  size: number;
  color: string;
  opacity: number;
  uppercase: boolean;
  tracking: number;
  lineHeight: number;
  align: TextAlign;
  outline: number;
  outlineColor: string;
  shadow: number;
  boxColor?: string | null;
  boxOpacity: number;
  boxPadding: number;
  boxRadius: number;
  barColor?: string | null;
  scrim: number;
  secondary?: TextSecondary | null;
  /** Karaoke (subtitles): colour of the word being said and the times of every word in reading order, in seconds from the start of the item. */
  highlight?: { color: string; words: { start: number; end: number }[] } | null;
  x: number;
  y: number;
  maxWidth: number;
  animation: TextAnimation;
  template?: string | null;
  auto?: string | null;
  locked?: boolean;
  /** Follows an object of a video scene. */
  track?: TrackSpec | null;
  /** Baked from `track` by the server, per frame of the item. */
  path?: TrackPoint[] | null;
}

export interface PlanText {
  id: string;
  startFrame: number;
  frames: number;
  item: TextItem;
}

export interface ActiveText {
  text: PlanText;
  /** Seconds into the item. */
  t: number;
  /** Item length in seconds. */
  duration: number;
}

export interface PlanIntro {
  place?: string | null;
  date?: string | null;
  /** Look of the text: `classic`, `serif`, `script`, `cinema`, `typewriter` or `bold`. Absent = classic. */
  style?: string | null;
}

export interface PlanTransition {
  fromClip: string;
  toClip: string;
  startFrame: number;
  frames: number;
  name: string;
  params: Record<string, unknown>;
}

export interface PlanTitle {
  text: string;
  startFrame: number;
  frames: number;
  fadeFrames: number;
}

export interface RenderPlan {
  version: number;
  filmId: string;
  width: number;
  height: number;
  fps: { num: number; den: number };
  totalFrames: number;
  duration: number;
  fadeInFrames: number;
  fadeOutFrames: number;
  clips: PlanClip[];
  transitions: PlanTransition[];
  titles: PlanTitle[];
  /** Text items on the frame timeline (absent in plans made before the text layer). */
  texts?: PlanText[];
  /** Pictures, videos and stickers over the film (absent in plans made before lot 6b). */
  overlays?: PlanOverlay[];
  /** Film-wide look, added to every clip's own. */
  look?: Look | null;
  /** 3D LUTs by key (the `lut` field of a look). */
  luts?: Record<string, PlanLut> | null;
  /** Imported transitions and image effects ("Mis efectos") the film uses, with their code. */
  customShaders?: CustomShader[] | null;
  /** Mask image files (absolute paths) of the luma / displacement transitions the film uses, by transition name. */
  transitionMasks?: Record<string, string> | null;
  /** Language of the texts the renderer draws itself (map labels): `en` or `es`; absent in plans made before it was sent. */
  locale?: string | null;
}

export interface LayerState {
  clip: PlanClip;
  localFrame: number;
}

export interface TitleState {
  title: PlanTitle;
  alpha: number;
}

export interface FrameState {
  frame: number;
  layers: LayerState[];
  transition: PlanTransition | null;
  /** Transition progress in 0..1 (only meaningful when `transition` is set). */
  progress: number;
  /** Fade from/to black, 0..1. */
  fade: number;
  title: TitleState | null;
  /** Text items visible at this frame, in drawing order. */
  texts: ActiveText[];
  /** Overlays visible at this frame, bottom first (absent in frame states built by hand before lot 6b). */
  overlays?: ActiveOverlay[];
}

/**
 * Text layout shared by the opening slide and the chapter cards. Sizes follow a reference height so that a portrait film (9:16) does not get
 * giant letters, and the chapter card sits higher in portrait so it stays clear of the phone's own bottom controls (about the lowest 22 %).
 */
export function textLayout(width: number, height: number): { ref: number; portrait: boolean; titleBaseline: number; titleBandStart: number; maxTextWidth: number } {
  const portrait = height > width;
  return {
    ref: Math.min(height, width * 0.75),
    portrait,
    titleBaseline: portrait ? 0.74 : 0.88,
    titleBandStart: portrait ? 0.48 : 0.55,
    maxTextWidth: portrait ? 0.84 : 0.8,
  };
}

/** Fade-in of the opening slide's text, in seconds: it appears after a short beat and takes this long. */
export const INTRO_TEXT = { delay: 0.35, fade: 1.0 } as const;

/** Opacity (0..1) of the opening slide's text at a local frame: smooth fade-in. */
export function introTextAlpha(localFrame: number, fps: number): number {
  const t = (localFrame / fps - INTRO_TEXT.delay) / INTRO_TEXT.fade;
  const c = Math.min(1, Math.max(0, t));
  return 0.5 - 0.5 * Math.cos(Math.PI * c);
}

export function ease(easing: Easing, t: number): number {
  switch (easing) {
    case 'ease-in':
      return t * t;
    case 'ease-out':
      return 1 - (1 - t) * (1 - t);
    case 'ease-in-out':
      return 0.5 - 0.5 * Math.cos(Math.PI * t);
    case 'ease-out-cubic':
      return 1 - Math.pow(1 - t, 3);
    case 'ease-out-back':
      return 1 + 2.70158 * Math.pow(t - 1, 3) + 1.70158 * Math.pow(t - 1, 2);
    default:
      return t;
  }
}

/** Ken Burns window (layout space, top-left origin) at a local frame of a clip. Full frame when the clip has none. */
export function windowAt(clip: PlanClip, localFrame: number, fps = 25): Rect {
  const kb = clip.kenBurns;
  if (!kb) {
    return { x: 0, y: 0, w: 1, h: 1 };
  }
  if (kb.timing && kb.timing.length > 0) {
    return cameraPathAt(kb, localFrame, clip.frames, fps);
  }
  const t = clip.frames <= 1 ? 1 : Math.min(1, Math.max(0, localFrame / (clip.frames - 1)));
  const e = ease(kb.easing, t);
  if (kb.via && kb.via.length > 0) {
    const points = [kb.from, ...kb.via, kb.to];
    const scaled = e * (points.length - 1);
    const i = Math.min(points.length - 2, Math.floor(scaled));
    const k = scaled - i;
    const a = points[i] as Rect;
    const b = points[i + 1] as Rect;
    return { x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k, w: a.w + (b.w - a.w) * k, h: a.h + (b.h - a.h) * k };
  }
  return {
    x: kb.from.x + (kb.to.x - kb.from.x) * e,
    y: kb.from.y + (kb.to.y - kb.from.y) * e,
    w: kb.from.w + (kb.to.w - kb.from.w) * e,
    h: kb.from.h + (kb.to.h - kb.from.h) * e,
  };
}

/** Clips by id, built once per clip list (describeFrame runs for every frame: rebuilding it each time made long films quadratic). */
const clipIndexes = new WeakMap<PlanClip[], Map<string, PlanClip>>();

function clipIndex(clips: PlanClip[]): Map<string, PlanClip> {
  let index = clipIndexes.get(clips);
  if (!index || index.size !== clips.length) {
    index = new Map(clips.map((c) => [c.id, c]));
    clipIndexes.set(clips, index);
  }
  return index;
}

/** What is visible at an output frame: layers, transition progress, fade and title card. */
export function describeFrame(plan: RenderPlan, frame: number): FrameState {
  const clipById = clipIndex(plan.clips);
  const transition =
    plan.transitions.find((t) => frame >= t.startFrame && frame < t.startFrame + t.frames) ?? null;
  const layers: LayerState[] = [];
  let progress = 0;

  if (transition) {
    const from = clipById.get(transition.fromClip);
    const to = clipById.get(transition.toClip);
    if (!from || !to) {
      throw new Error(`Transition references unknown clip (${transition.fromClip} -> ${transition.toClip})`);
    }
    layers.push({ clip: from, localFrame: frame - from.startFrame });
    layers.push({ clip: to, localFrame: frame - to.startFrame });
    progress = (frame - transition.startFrame + 0.5) / transition.frames;
  } else {
    let current: PlanClip | undefined;
    for (const c of plan.clips) {
      if (frame >= c.startFrame && frame < c.startFrame + c.frames) {
        current = c;
      }
    }
    const clip = current ?? plan.clips[plan.clips.length - 1];
    if (!clip) {
      throw new Error('The plan has no clips.');
    }
    layers.push({ clip, localFrame: Math.min(clip.frames - 1, Math.max(0, frame - clip.startFrame)) });
  }

  let fade = 1;
  if (plan.fadeInFrames > 0 && frame < plan.fadeInFrames) {
    fade = Math.min(fade, (frame + 0.5) / plan.fadeInFrames);
  }
  const fromEnd = plan.totalFrames - frame;
  if (plan.fadeOutFrames > 0 && fromEnd <= plan.fadeOutFrames) {
    fade = Math.min(fade, (fromEnd - 0.5) / plan.fadeOutFrames);
  }

  let title: TitleState | null = null;
  for (const t of plan.titles) {
    if (frame >= t.startFrame && frame < t.startFrame + t.frames) {
      const into = frame - t.startFrame;
      const left = t.startFrame + t.frames - frame;
      const f = Math.max(1, t.fadeFrames);
      title = { title: t, alpha: Math.min(1, (into + 0.5) / f, (left - 0.5) / f) };
      break;
    }
  }

  const fpsValue = plan.fps.num / plan.fps.den;
  const texts: ActiveText[] = [];
  for (const t of plan.texts ?? []) {
    if (frame >= t.startFrame && frame < t.startFrame + t.frames) {
      texts.push({ text: t, t: (frame - t.startFrame) / fpsValue, duration: t.frames / fpsValue });
    }
  }

  const overlays: ActiveOverlay[] = [];
  for (const o of plan.overlays ?? []) {
    if (frame >= o.startFrame && frame < o.startFrame + o.frames) {
      overlays.push({ overlay: o, t: (frame - o.startFrame) / fpsValue, duration: o.frames / fpsValue, localFrame: frame - o.startFrame });
    }
  }

  return { frame, layers, transition, progress, fade: Math.min(1, Math.max(0, fade)), title, texts, overlays };
}
