import { overlayBox, safeRect, type OverlayItem, type ParticleSpec } from 'muninn-renderer';
import { visibleSeconds } from './edit';
import { f, t } from './i18n';
import type { Clip, Film, Project } from './types';

export type { OverlayItem };

function withFilm(project: Project, change: (film: Film) => Film): Project {
  const film = project.films[0];
  return film ? { ...project, films: [change(film), ...project.films.slice(1)] } : project;
}

export function overlays(film: Film): OverlayItem[] {
  return film.overlays ?? [];
}

export function addOverlay(project: Project, item: OverlayItem): Project {
  return withFilm(project, (f) => ({ ...f, overlays: [...overlays(f), item] }));
}

export function patchOverlay(project: Project, id: string, change: Partial<OverlayItem>): Project {
  return withFilm(project, (f) => ({ ...f, overlays: overlays(f).map((o) => (o.id === id ? { ...o, ...change } : o)) }));
}

export function removeOverlay(project: Project, id: string): Project {
  return withFilm(project, (f) => ({ ...f, overlays: overlays(f).filter((o) => o.id !== id) }));
}

/** Moves an overlay up or down in the drawing order (later = on top). */
export function reorderOverlay(project: Project, id: string, direction: 1 | -1): Project {
  return withFilm(project, (f) => {
    const list = [...overlays(f)];
    const i = list.findIndex((o) => o.id === id);
    const j = i + direction;
    if (i < 0 || j < 0 || j >= list.length) {
      return f;
    }
    [list[i], list[j]] = [list[j] as OverlayItem, list[i] as OverlayItem];
    return { ...f, overlays: list };
  });
}

/** Sets or clears one field of the end of a movement; an empty motion goes away. */
export function patchMotion(item: OverlayItem, change: Partial<NonNullable<OverlayItem['motion']>> | null): OverlayItem['motion'] {
  if (change === null) {
    return null;
  }
  return { easing: 'ease-in-out', ...(item.motion ?? {}), ...change };
}

/** What kind of thing an overlay is, for names and icons. */
export function overlayLabel(item: OverlayItem): string {
  if (item.kind === 'sticker') {
    return t('overlay.label.sticker');
  }
  if (item.kind === 'particles') {
    return t('overlay.label.particles');
  }
  if (item.kind === 'blur') {
    return item.source === 'blur:mosaic' ? t('overlay.label.mosaic') : t('overlay.label.blur');
  }
  if (item.role === 'logo') {
    return t('overlay.label.logo');
  }
  return item.kind === 'video' ? t('overlay.label.video') : t('overlay.label.photo');
}

/** What a layer shows under its name: where and when its picture was taken when the film has that picture, never a file name like «Pizza_12.jpg». */
export function overlayDescription(item: OverlayItem, film: Film): string {
  if (item.kind === 'sticker') {
    return '';
  }
  if (item.kind === 'blur') {
    return '';
  }
  const clip = film.tracks.visual.find((c) => c.source === item.source);
  const date = clip?.takenAt ? new Date(clip.takenAt) : null;
  const when = date && !Number.isNaN(date.getTime()) ? f.date(date) : null;
  const parts = [clip?.place?.name, when].filter((x): x is string => !!x);
  return parts.join(' · ');
}

export function fileName(path: string): string {
  return path.split(/[\\/]/).pop() ?? path;
}

/** Seconds from the start of the film at which an overlay begins (clip-anchored overlays follow their scene). */
export function overlayStartSeconds(item: OverlayItem, film: Film, clipStarts: Map<string, number>, total: number): number | null {
  if (item.anchor === 'time') {
    return item.start;
  }
  if (item.anchor === 'end') {
    return Math.max(0, total - item.duration + item.start);
  }
  const s = item.clipId ? clipStarts.get(item.clipId) : undefined;
  return s === undefined ? null : s + item.start;
}

/** Re-anchors an overlay so that it starts at `seconds` of the film, on the scene that is on screen then. */
export function startAt(item: OverlayItem, seconds: number, film: Film, clipStarts: Map<string, number>): Pick<OverlayItem, 'anchor' | 'clipId' | 'start'> {
  if (item.anchor === 'clip' && item.clipId) {
    // Stay on the same scene while it is inside it; relative to its start.
    const base = clipStarts.get(item.clipId);
    if (base !== undefined) {
      return { anchor: 'clip', clipId: item.clipId, start: Math.max(0, Math.round((seconds - base) * 10) / 10) };
    }
  }
  if (item.anchor === 'end') {
    return { anchor: 'time', clipId: null, start: Math.max(0, seconds) };
  }
  let best: Clip | null = null;
  for (const c of film.tracks.visual) {
    const s = clipStarts.get(c.id);
    if (s !== undefined && s <= seconds + 0.001) {
      best = c;
    }
  }
  return best && item.anchor === 'clip'
    ? { anchor: 'clip', clipId: best.id, start: Math.max(0, Math.round((seconds - (clipStarts.get(best.id) ?? 0)) * 10) / 10) }
    : { anchor: 'time', clipId: null, start: Math.max(0, Math.round(seconds * 10) / 10) };
}

export interface Snap {
  x: number;
  y: number;
  guideX?: number;
  guideY?: number;
}

/** Snapping for the centre of an overlay (fractions of the frame): the centre lines, the thirds and the safe area, so that its edges meet them as well. */
export function snapCentre(x: number, y: number, halfW: number, halfH: number, frame: { width: number; height: number }): Snap {
  const safe = safeRect(frame.width, frame.height);
  const left = safe.x / frame.width;
  const right = (safe.x + safe.w) / frame.width;
  const top = safe.y / frame.height;
  const bottom = (safe.y + safe.h) / frame.height;
  const xs: [number, number][] = [
    [0.5, 0.5],
    [left + halfW, left],
    [right - halfW, right],
    [1 / 3, 1 / 3],
    [2 / 3, 2 / 3],
  ];
  const ys: [number, number][] = [
    [0.5, 0.5],
    [top + halfH, top],
    [bottom - halfH, bottom],
    [1 / 3, 1 / 3],
    [2 / 3, 2 / 3],
  ];
  const limit = 0.014;
  let ox = x;
  let oy = y;
  let guideX: number | undefined;
  let guideY: number | undefined;
  let bx = limit;
  let by = limit;
  for (const [target, guide] of xs) {
    const d = Math.abs(x - target);
    if (d < bx) {
      bx = d;
      ox = target;
      guideX = guide;
    }
  }
  for (const [target, guide] of ys) {
    const d = Math.abs(y - target);
    if (d < by) {
      by = d;
      oy = target;
      guideY = guide;
    }
  }
  return { x: ox, y: oy, guideX, guideY };
}

/** The unrotated box of an overlay in fractions of the frame, as the renderer places it. */
export function boxFractions(item: OverlayItem, frame: { width: number; height: number }, end = false): { cx: number; cy: number; w: number; h: number; rot: number } {
  const b = overlayBox(item, item.sourceWidth, item.sourceHeight, frame.width, frame.height, end);
  return { cx: b.cx / frame.width, cy: b.cy / frame.height, w: b.w / frame.width, h: b.h / frame.height, rot: (b.rot * 180) / Math.PI };
}

/** Where a new collage takes its photos from: the picked scenes, or the scene under the playhead. */
export function collageSources(film: Film, picked: string[], currentId: string | null): string[] {
  const photos = film.tracks.visual.filter((c) => c.kind === 'photo');
  const chosen = photos.filter((c) => picked.includes(c.id)).map((c) => c.id);
  if (chosen.length > 0) {
    return chosen;
  }
  const here = photos.find((c) => c.id === currentId) ?? photos[0];
  return here ? [here.id] : [];
}

export type SplitSlot = 'full' | 'left' | 'right' | 'top' | 'bottom';

export function splitSlots(): { value: SplitSlot; label: string }[] {
  return [
    { value: 'left', label: t('overlay.split.left') },
    { value: 'right', label: t('overlay.split.right') },
    { value: 'top', label: t('overlay.split.top') },
    { value: 'bottom', label: t('overlay.split.bottom') },
    { value: 'full', label: t('overlay.split.full') },
  ];
}

/** The placement that makes an overlay fill a half (or all) of the frame: split screen with the scene under it, or two overlays side by side. */
export function splitPlacement(slot: SplitSlot, frame: { width: number; height: number }): Partial<OverlayItem> {
  const base = { role: 'photo', rotation: 0, radius: 0, border: 0, shadow: 0, opacity: 1, fit: 'cover' as const, zoom: 1, motion: null };
  const w = frame.width;
  const h = frame.height;
  switch (slot) {
    case 'left':
      return { ...base, width: 0.5, aspect: (0.5 * w) / h, x: 0.25, y: 0.5 };
    case 'right':
      return { ...base, width: 0.5, aspect: (0.5 * w) / h, x: 0.75, y: 0.5 };
    case 'top':
      return { ...base, width: 1, aspect: w / (0.5 * h), x: 0.5, y: 0.25 };
    case 'bottom':
      return { ...base, width: 1, aspect: w / (0.5 * h), x: 0.5, y: 0.75 };
    default:
      return { ...base, width: 1, aspect: w / h, x: 0.5, y: 0.5 };
  }
}

/** Which slot an overlay currently fills (to light up its button), or null. */
export function splitSlotOf(item: Pick<OverlayItem, 'x' | 'y' | 'width' | 'aspect'>, frame: { width: number; height: number }): SplitSlot | null {
  for (const s of splitSlots()) {
    const p = splitPlacement(s.value, frame);
    if (Math.abs((p.x ?? 0) - item.x) < 0.01 && Math.abs((p.y ?? 0) - item.y) < 0.01 && Math.abs((p.width ?? 0) - item.width) < 0.01 && Math.abs((p.aspect ?? 0) - item.aspect) < 0.02) {
      return s.value;
    }
  }
  return null;
}

// ---- what each control of the layer panels writes, besides the value itself ----

export function wholeFilm(filmSeconds: number): Pick<OverlayItem, 'anchor' | 'clipId' | 'start' | 'duration'> {
  return { anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10) };
}

/** From the beginning to the end of a scene: someone hiding a face expects it hidden for the whole of it. */
export function wholeScene(film: Film, clipId: string): Pick<OverlayItem, 'start' | 'duration'> {
  return { start: 0, duration: Math.max(0.5, Math.round(visibleSeconds(film, film.tracks.visual.findIndex((c) => c.id === clipId)) * 10) / 10) };
}

/** Hangs a layer on the scene that is on screen when it starts, or on a time of the film; it starts at the same moment. */
export function anchorTo(item: OverlayItem, anchor: 'clip' | 'time', clipStarts: Map<string, number>): Partial<OverlayItem> {
  if (anchor === 'time') {
    const base = item.clipId ? clipStarts.get(item.clipId) : undefined;
    return { anchor: 'time', clipId: null, start: Math.max(0, (base ?? 0) + item.start) };
  }
  let best: string | null = null;
  for (const [cid, s] of clipStarts) {
    if (s <= item.start + 0.001 && (best === null || s >= (clipStarts.get(best) ?? 0))) {
      best = cid;
    }
  }
  return best ? { anchor: 'clip', clipId: best, start: Math.max(0, item.start - (clipStarts.get(best) ?? 0)) } : {};
}

/** The shape a picture is cut to: the round ones need a square picture, and no shape gives it back its own. */
export function shapeOf(item: OverlayItem, shape: string): Partial<OverlayItem> {
  return {
    mask: { ...item.mask, shape },
    ...(['circle', 'heart', 'star', 'soft'].includes(shape) && item.aspect === 0 ? { aspect: 1 } : {}),
    ...(shape === 'none' && item.aspect === 1 && item.kind !== 'sticker' ? { aspect: 0 } : {}),
  };
}

/** A movement to where there is more room, for the person to change. */
export function startMovement(item: OverlayItem): Partial<OverlayItem> {
  const dx = item.x > 0.5 ? -0.22 : 0.22;
  return { motion: patchMotion(item, { x: Math.min(0.9, Math.max(0.1, item.x + dx)), y: item.y, width: item.width, rotation: item.rotation }) };
}

/** A small logo in the top right corner for the whole film. */
export function asLogo(item: OverlayItem, filmSeconds: number): Partial<OverlayItem> {
  return { role: 'logo', ...wholeFilm(filmSeconds), width: 0.11, x: 0.9, y: 0.11, rotation: 0, opacity: 0.85, fit: 'contain', radius: 0, border: 0, shadow: 0, mask: { ...item.mask, shape: 'none' }, aspect: 0, motion: null, animation: { ...item.animation, in: 'fade', out: 'fade', emphasis: 'none' } };
}

/** One side of the picture fades away. */
export function fadeSide(item: OverlayItem, on: boolean): Partial<OverlayItem> {
  return { mask: { ...item.mask, gradient: on ? { angle: 0, from: 0.4, to: 1 } : null } };
}

export function fadeFrom(item: OverlayItem, from: number): Partial<OverlayItem> {
  const gradient = item.mask.gradient;
  return gradient ? { mask: { ...item.mask, gradient: { ...gradient, from, to: Math.max(gradient.to, from + 0.05) } } } : {};
}

/** Which colour of the list is being made transparent. */
export function keyChoice(item: OverlayItem): string {
  const k = item.key;
  if (k.mode === 'chroma') {
    return k.color.toLowerCase() === '#0040ff' ? 'blue' : 'green';
  }
  if (k.mode === 'luma') {
    return k.invert ? 'light' : 'dark';
  }
  return 'none';
}

function keyFor(choice: string, item: OverlayItem): OverlayItem['key'] {
  const base = { ...item.key, tolerance: item.key.mode === 'none' ? (choice === 'dark' || choice === 'light' ? 0.3 : 0.35) : item.key.tolerance };
  switch (choice) {
    case 'green':
      return { ...base, mode: 'chroma', color: '#00ff00', invert: false };
    case 'blue':
      return { ...base, mode: 'chroma', color: '#0040ff', invert: false };
    case 'dark':
      return { ...base, mode: 'luma', invert: false };
    case 'light':
      return { ...base, mode: 'luma', invert: true };
    default:
      return { ...item.key, mode: 'none' };
  }
}

/** Makes a colour of the layer transparent (green, blue, dark, light, or none). The edges it had would show the rectangle again. */
export function removeColour(item: OverlayItem, choice: string): Partial<OverlayItem> {
  return { key: keyFor(choice, item), ...(choice !== 'none' ? { border: 0, shadow: 0, radius: 0 } : {}) };
}

/** Another kind of particles, with the amount and the colours that go with it. */
export function particlesOf(spec: ParticleSpec, style: { id: ParticleSpec['style']; density: number }): Partial<OverlayItem> {
  return { particles: { ...spec, style: style.id, density: style.density, color: null }, source: `particles:${style.id}` };
}

export function blurShape(item: OverlayItem, shape: string): Partial<OverlayItem> {
  return { mask: { ...item.mask, shape }, radius: shape === 'none' ? 0.1 : item.radius };
}

/** Width of a tracked box as a fraction of the frame, with a margin around the object (the picture may be cropped by the frame). */
function frameWidthOf(boxW: number, clip: { sourceWidth: number; sourceHeight: number; fit: string }, frame: { width: number; height: number }): number {
  const sx = frame.width / Math.max(1, clip.sourceWidth);
  const sy = frame.height / Math.max(1, clip.sourceHeight);
  const scale = clip.fit === 'cover' ? Math.max(sx, sy) : Math.min(sx, sy);
  return Math.min(1, Math.max(0.03, (boxW * 1.4 * clip.sourceWidth * scale) / frame.width));
}

/** A blur that starts following something takes the size of what it follows. */
export function blurOnTrack(item: OverlayItem, change: Partial<OverlayItem>, film: Film, frame: { width: number; height: number }): Partial<OverlayItem> {
  const tracked = change.track && change.track !== item.track && change.track.boxW !== item.track?.boxW ? film.tracks.visual.find((c) => c.id === change.track!.clipId) : undefined;
  const size = tracked && change.track ? { width: frameWidthOf(change.track.boxW, tracked, frame) } : {};
  return { ...change, ...size };
}
