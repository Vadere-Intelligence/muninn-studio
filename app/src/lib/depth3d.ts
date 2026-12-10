// «Foto en 3D»: a still photo with a gentle camera move where the foreground moves against the background. Mirrors `Depth3dSpec` / `Depth3dPolicy` in Muninn.Core.
import { mapClip } from './edit';
import { rpc } from './rpc';
import type { Clip, Depth3dSpec, Film, Project } from './types';

export type Depth3dMotion = 'orbit' | 'slide' | 'dolly';

export const DEPTH3D_MOTIONS: readonly Depth3dMotion[] = ['orbit', 'slide', 'dolly'];

/** The strength used when the scene does not say (the same as `Depth3dPolicy.DefaultAmount`). */
export const DEPTH3D_DEFAULT_AMOUNT = 0.5;

/** Why a scene cannot be shown in 3D (null when it can): a diptych, a collage, a video or a panorama never are. */
export type Depth3dBlock = 'pair' | 'collage' | 'video' | 'panorama';

export function depth3dBlock(clip: Clip): Depth3dBlock | null {
  if (clip.kind === 'video') {
    return 'video';
  }
  if (clip.kind === 'collage') {
    return 'collage';
  }
  if (clip.kind !== 'photo') {
    return 'video';
  }
  if (clip.pair) {
    return 'pair';
  }
  return clip.panorama && clip.panorama !== 'off' ? 'panorama' : null;
}

export const depth3dOn = (clip: Clip): boolean => clip.depth3d?.enabled !== false && !!clip.depth3d;

export const depth3dAmount = (clip: Clip): number => Math.min(1, Math.max(0, clip.depth3d?.amount ?? DEPTH3D_DEFAULT_AMOUNT));

export const depth3dMotion = (clip: Clip): Depth3dMotion => (DEPTH3D_MOTIONS.find((m) => m === clip.depth3d?.motion) ?? 'orbit');

/**
 * The scene with its 3D settings changed. A change by hand locks the scene (the director keeps it when the film is made again) and drops the «automatic» mark.
 * `null` takes the effect away; for a scene the director had chosen it is kept as «off» instead, so the automatic mode does not choose it again.
 */
export function setDepth3d(project: Project, clipId: string, change: Partial<Depth3dSpec> | null): Project {
  return mapClip(project, clipId, (c) => {
    if (change === null) {
      if (c.depth3d?.auto) {
        return { ...c, depth3d: { ...c.depth3d, enabled: false, auto: null }, locked: true };
      }
      const rest = { ...c };
      delete rest.depth3d;
      return rest;
    }
    const base: Depth3dSpec = { enabled: true, ...(c.depth3d ?? {}) };
    const merged: Depth3dSpec = { ...base, ...change };
    delete merged.auto;
    return { ...c, depth3d: merged, locked: true };
  });
}

/** «Fotos en 3D automáticas» of the film. */
export const depth3dAutoOn = (film: Film | undefined): boolean => film?.depth3dAuto === true;

/** How many scenes of the film are shown in 3D, and how many of those the director chose. */
export function depth3dCount(film: Film | undefined): { all: number; auto: number } {
  const clips = film?.tracks.visual ?? [];
  return { all: clips.filter(depth3dOn).length, auto: clips.filter((c) => depth3dOn(c) && c.depth3d?.auto === true).length };
}

/** The film's setting on or off: on, the photos with a clear foreground become 3D photos; off, only the ones the director made are put back. Returns the new project (the caller adopts it). */
export async function applyDepth3d(project: Project, enabled: boolean): Promise<Project> {
  return (await rpc<{ project: Project }>('depth3d.apply', { project, enabled }).promise).project;
}
