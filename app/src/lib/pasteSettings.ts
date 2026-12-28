import { RASTER_KINDS, type LocalMask, type Look, type PortraitRetouch } from 'muninn-renderer';
import { mapClip } from './edit';
import { tidyLook } from './look';
import { t } from './i18n';
import type { Clip, KenBurns, Project, Transition, VideoEdit } from './types';
import { editOf, withVideoEdit } from './video';

/** What "Pegar ajustes" can carry from one scene to many. */
export type PastePart = 'look' | 'frame' | 'effects' | 'transition';

export function pasteParts(): { id: PastePart; label: string; hint: string }[] {
  return [
    { id: 'look', label: t('inspector.paste.look'), hint: t('inspector.paste.lookHint') },
    { id: 'frame', label: t('inspector.paste.frame'), hint: t('inspector.paste.frameHint') },
    { id: 'effects', label: t('inspector.paste.effects'), hint: t('inspector.paste.effectsHint') },
    { id: 'transition', label: t('inspector.paste.transition'), hint: t('inspector.paste.transitionHint') },
  ];
}

/** Look fields by what they are for. Red eyes, spot strokes and the background blur (its subject selection is this picture's) are about one picture, so they never travel. The same goes for the AI selections (rasters) inside the masks and for the choice of faces of the portrait: the target keeps its own. */
const FRAME_LOOK: (keyof Look)[] = ['crop', 'rotate', 'straighten', 'perspective'];
const EFFECT_LOOK: (keyof Look)[] = ['vignette', 'grain', 'glow', 'blur', 'leak', 'leakAmount', 'restore', 'restoreAmount', 'colorize', 'colorizeAmount', 'artStyle', 'artStyleAmount', 'upscale', 'portrait'];
const NEVER: (keyof Look)[] = ['redEye', 'spots', 'backgroundBlur'];

function partOf(key: keyof Look): PastePart | null {
  if (NEVER.includes(key)) {
    return null;
  }
  if (FRAME_LOOK.includes(key)) {
    return 'frame';
  }
  return EFFECT_LOOK.includes(key) ? 'effects' : 'look';
}

const isRasterMask = (m: LocalMask): boolean => !!m.raster || RASTER_KINDS.includes(m.kind);

/** What of a scene's look can be copied: no AI selections (their baked raster is this picture's silhouette) and no choice of faces. */
function portable(k: string, v: unknown): unknown {
  if (k === 'masks') {
    const kept = ((v as LocalMask[] | null) ?? []).filter((m) => !isRasterMask(m));
    return kept.length > 0 ? kept : undefined;
  }
  if (k === 'portrait' && v && typeof v === 'object') {
    return { ...(v as PortraitRetouch), faces: null, centers: null };
  }
  return v;
}

function pickLook(look: Look | null | undefined, part: PastePart): Partial<Look> {
  const out: Record<string, unknown> = {};
  for (const [k, raw] of Object.entries(look ?? {})) {
    if (partOf(k as keyof Look) !== part || raw === undefined) {
      continue;
    }
    const v = portable(k, raw);
    if (v !== undefined) {
      out[k] = structuredClone(v);
    }
  }
  return out as Partial<Look>;
}

function withoutPart(look: Look | null | undefined, part: PastePart): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const [k, v] of Object.entries(look ?? {})) {
    if (partOf(k as keyof Look) !== part) {
      out[k] = v;
    }
  }
  return out;
}

/** The settings of one scene, ready to paste: a copy, so later edits of the scene do not change it. */
export interface SettingsSnapshot {
  sourceId: string;
  kind: Clip['kind'];
  look: Partial<Look>;
  frameLook: Partial<Look>;
  effectsLook: Partial<Look>;
  kenBurns: KenBurns | null;
  fit: Clip['fit'];
  panorama: Clip['panorama'] | null;
  /** Of a video: what the panel of the video says («off» too, so that pasting it takes it away). */
  stabilize: NonNullable<VideoEdit['stabilize']> | null;
  transition: Transition | null;
}

const stabilizeOf = (clip: Clip): NonNullable<VideoEdit['stabilize']> => editOf(clip).stabilize ?? 'off';

export function copySettings(clip: Clip): SettingsSnapshot {
  return structuredClone({
    sourceId: clip.id,
    kind: clip.kind,
    look: pickLook(clip.look, 'look'),
    frameLook: pickLook(clip.look, 'frame'),
    effectsLook: pickLook(clip.look, 'effects'),
    kenBurns: clip.kenBurns ?? null,
    fit: clip.fit,
    panorama: clip.panorama ?? null,
    stabilize: clip.kind === 'video' ? stabilizeOf(clip) : null,
    transition: clip.transition ?? null,
  });
}

/** Parts that the scene actually has something to give for. */
export function availableParts(s: SettingsSnapshot): PastePart[] {
  const parts: PastePart[] = [];
  if (s.kind === 'photo') {
    parts.push('look');
  }
  parts.push('frame');
  if (s.kind === 'photo' || s.stabilize !== null) {
    parts.push('effects');
  }
  if (s.transition) {
    parts.push('transition');
  }
  return parts;
}

function applyTo(clip: Clip, s: SettingsSnapshot, parts: PastePart[]): Clip {
  let next = structuredClone(clip);
  const sameKind = clip.kind === s.kind;
  let look: Record<string, unknown> | null = null;
  const setPart = (part: PastePart, values: Partial<Look>): void => {
    look = { ...withoutPart((look as Look | null) ?? next.look, part), ...structuredClone(values) };
  };
  if (clip.kind === 'photo') {
    if (parts.includes('look') && s.kind === 'photo') {
      setPart('look', s.look);
    }
    if (parts.includes('frame') && s.kind === 'photo') {
      setPart('frame', s.frameLook);
    }
    if (parts.includes('effects') && s.kind === 'photo') {
      setPart('effects', s.effectsLook);
    }
  }
  if (look !== null) {
    // The target keeps what belongs to its own picture: its AI selections and its choice of faces.
    const merged = look as Record<string, unknown>;
    const own = clip.look;
    if (parts.includes('look') && s.kind === 'photo') {
      const ownRaster = (own?.masks ?? []).filter(isRasterMask);
      const masks = [...((merged.masks as LocalMask[] | undefined) ?? []), ...ownRaster];
      if (masks.length > 0) {
        merged.masks = masks;
      } else {
        delete merged.masks;
      }
    }
    if (parts.includes('effects') && s.kind === 'photo' && merged.portrait && typeof merged.portrait === 'object') {
      merged.portrait = { ...(merged.portrait as PortraitRetouch), faces: own?.portrait?.faces ?? null, centers: own?.portrait?.centers ?? null };
    }
    next = { ...next, look: tidyLook(merged as Look) };
  }
  if (parts.includes('frame') && sameKind && (clip.kind === 'photo' || clip.kind === 'video')) {
    next = { ...next, kenBurns: structuredClone(s.kenBurns), fit: s.fit, locked: true };
    if (clip.kind === 'photo') {
      next = { ...next, panorama: s.panorama };
    }
  }
  if (parts.includes('effects') && clip.kind === 'video' && s.stabilize !== null && s.stabilize !== stabilizeOf(next)) {
    next = withVideoEdit(next, { stabilize: s.stabilize });
  }
  if (parts.includes('transition') && s.transition) {
    next = { ...next, transition: { ...structuredClone(s.transition), locked: true } };
  }
  return next;
}

/**
 * Pastes the settings on every listed scene. The last scene of the film has no outgoing transition, so it is left without one.
 * Returns the project and how many scenes really changed.
 */
export function pasteSettings(project: Project, ids: string[], snapshot: SettingsSnapshot, parts: PastePart[]): { project: Project; changed: number } {
  const film = project.films[0];
  const lastId = film?.tracks.visual[film.tracks.visual.length - 1]?.id;
  let changed = 0;
  let next = project;
  for (const id of ids) {
    if (id === snapshot.sourceId) {
      continue;
    }
    next = mapClip(next, id, (c) => {
      const applied = applyTo(c, snapshot, id === lastId ? parts.filter((p) => p !== 'transition') : parts);
      if (JSON.stringify(applied) !== JSON.stringify(c)) {
        changed++;
      }
      return applied;
    });
  }
  return { project: next, changed };
}

// ---- the clipboard (one per window, shared by the inspector and the shortcut) ----

let current: SettingsSnapshot | null = null;
const listeners = new Set<() => void>();

export function settingsClipboard(): SettingsSnapshot | null {
  return current;
}

export function setSettingsClipboard(snapshot: SettingsSnapshot | null): void {
  current = snapshot;
  listeners.forEach((l) => l());
}

export function subscribeSettingsClipboard(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}
