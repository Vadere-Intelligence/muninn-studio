import { visibleSeconds } from './edit';
import { rpc } from './rpc';
import type { OverlayItem, Project } from './types';

export interface OverlayWhere {
  clipId: string | null;
  /** Seconds after the start of the scene (or of the film when there is no scene). */
  start: number;
}

/** Asks the server for an overlay (photo, video or `sticker:<id>`) with the defaults of its role. */
export async function createOverlay(project: Project, source: string, role: string | null, where: OverlayWhere): Promise<OverlayItem> {
  const reply = await rpc<{ item: OverlayItem }>('overlay.create', { project, source, role, clipId: where.clipId, start: where.start }).promise;
  const item = reply.item;
  const film = project.films[0];
  const index = where.clipId && film ? film.tracks.visual.findIndex((c) => c.id === where.clipId) : -1;
  if (role === 'blur' && film && index >= 0) {
    // Someone hiding a face expects it hidden for the whole scene; «Solo un rato» is the option.
    return { ...item, start: 0, duration: Math.max(0.5, Math.round(visibleSeconds(film, index) * 10) / 10) };
  }
  return item;
}

export async function createCollage(project: Project, clipIds: string[], templateId: string): Promise<{ project: Project; clipId: string }> {
  const reply = await rpc<{ project: Project; clipId: string }>('collage.create', { project, clipIds, templateId }).promise;
  return { project: reply.project, clipId: reply.clipId };
}
