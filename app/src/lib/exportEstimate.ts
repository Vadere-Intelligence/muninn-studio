// What the time estimate needs to know about an export, a disc or a burn: built from the project and the settings of the dialog.
import type { EstimateInput } from './estimate';
import { dimensions, type ExportSettings } from './exportProfiles';
import type { Project } from './types';

const FORMAT_CODEC: Record<string, string> = { prores: 'prores', webm: 'vp9', 'webm-av1': 'av1', mpeg2: 'mpeg2', avi: 'other', 'avi-mjpeg': 'other', wmv: 'other' };

export function projectFps(project: Project): number {
  const { num, den } = project.output.fps;
  return den > 0 ? num / den : 25;
}

function sceneCount(project: Project): number {
  return project.films.reduce((n, f) => n + f.tracks.visual.length, 0);
}

/** A file export: `seconds` is the film length (`render.estimate` gives it). */
export function filmInput(project: Project, settings: ExportSettings, seconds: number, hardware: boolean): EstimateInput {
  const { width, height } = dimensions(settings.resolution);
  return { kind: 'film', quantity: seconds, width, height, fps: settings.fps ?? projectFps(project), codec: FORMAT_CODEC[settings.format] ?? settings.codec, hdr: settings.hdr === true, hardware, clips: sceneCount(project) };
}

const DISC_SIZE: Record<string, { width: number; height: number }> = { bd: { width: 1920, height: 1080 }, uhd: { width: 3840, height: 2160 }, dvd: { width: 720, height: 576 }, avchd: { width: 1920, height: 1080 } };

/** A disc image (Blu-ray, 4K, DVD, AVCHD) of `seconds` of film in total. */
export function discInput(project: Project, format: 'bd' | 'uhd' | 'dvd' | 'avchd', seconds: number, hardware: boolean): EstimateInput {
  const size = DISC_SIZE[format]!;
  return { kind: 'disc', quantity: seconds, width: size.width, height: size.height, fps: format === 'dvd' ? 25 : projectFps(project), codec: format, hardware, clips: sceneCount(project) };
}

/** Burning an image of `bytes` at `speed` (0 = automatic). */
export function burnInput(bytes: number, speed: number): EstimateInput {
  return { kind: 'burn', quantity: Math.max(0.1, bytes / 1e9), speed };
}
