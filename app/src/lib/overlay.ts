import { overlayBox, safeRect, type OverlayItem } from 'muninn-renderer';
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
