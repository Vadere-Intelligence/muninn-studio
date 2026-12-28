import { t } from './i18n';
import type { TKey } from '../locales';
import type { Project, ReframeMode } from './types';

/** Ready-made settings for the MP4 export. `crf` is the x264-equivalent quality (lower = better); HEVC reaches it with a smaller file. */
/** Containers of the "Personalizado" export (see OutputFormats in Muninn.Core). MP4 keeps the video as it is; ProRes, WebM, MPEG-2 and AVI re-encode it. */
export type FormatId = 'mp4' | 'mkv' | 'mov' | 'prores' | 'webm' | 'webm-av1' | 'mpeg2' | 'avi' | 'avi-mjpeg' | 'wmv';

export const FORMATS: { id: FormatId; label: string; extension: string }[] = [
  { id: 'mp4', label: 'MP4', extension: 'mp4' },
  { id: 'mkv', label: 'MKV', extension: 'mkv' },
  { id: 'mov', label: 'MOV', extension: 'mov' },
  { id: 'prores', label: 'MOV ProRes 422 HQ', extension: 'mov' },
  { id: 'webm', label: 'WebM (VP9)', extension: 'webm' },
  { id: 'webm-av1', label: 'WebM (AV1)', extension: 'webm' },
  { id: 'mpeg2', label: 'MPEG-2', extension: 'mpg' },
  { id: 'avi', label: 'AVI (Xvid)', extension: 'avi' },
  { id: 'avi-mjpeg', label: 'AVI (MJPEG)', extension: 'avi' },
  { id: 'wmv', label: 'WMV', extension: 'wmv' },
];

const FORMAT_HINT: Record<FormatId, TKey> = {
  mp4: 'export.format.mp4.hint',
  mkv: 'export.format.mkv.hint',
  mov: 'export.format.mov.hint',
  prores: 'export.format.prores.hint',
  webm: 'export.format.webm.hint',
  'webm-av1': 'export.format.webmAv1.hint',
  mpeg2: 'export.format.mpeg2.hint',
  avi: 'export.format.avi.hint',
  'avi-mjpeg': 'export.format.aviMjpeg.hint',
  wmv: 'export.format.wmv.hint',
};

/** The one-line explanation of a container, in the active language. */
export function formatHint(id: FormatId): string {
  return t(FORMAT_HINT[id]);
}

/** Formats that keep the H.264 / HEVC picture of the renderer (the video choice applies to them). */
export const KEEPS_VIDEO: FormatId[] = ['mp4', 'mkv', 'mov'];

export type ProfileId = 'hq' | 'small' | 'mobile' | 'youtube' | 'custom';

export interface ExportSettings {
  /** `720p`, `1080p`, `2160p` or `WIDTHxHEIGHT`. */
  resolution: string;
  codec: 'h264' | 'hevc';
  crf: number;
  /** Frames per second, or null to keep the film's own. */
  fps: number | null;
  loudness: 'file' | 'online';
  format: FormatId;
  /** HDR10 (HEVC 10-bit, BT.2020, PQ). */
  hdr?: boolean;
  /** Make the missing frames with AI when the footage has fewer frames per second than the file (needs the RIFE model on the server). */
  smoothFps?: boolean;
}

export interface Profile {
  id: ProfileId;
  settings: ExportSettings;
}

export const PROFILES: Profile[] = [
  { id: 'hq', settings: { resolution: '1080p', codec: 'h264', crf: 18, fps: null, loudness: 'file', format: 'mp4' } },
  { id: 'small', settings: { resolution: '1080p', codec: 'hevc', crf: 20, fps: null, loudness: 'file', format: 'mp4' } },
  { id: 'mobile', settings: { resolution: '1080x1920', codec: 'h264', crf: 20, fps: null, loudness: 'file', format: 'mp4' } },
  { id: 'youtube', settings: { resolution: '2160p', codec: 'h264', crf: 16, fps: null, loudness: 'online', format: 'mp4' } },
  { id: 'custom', settings: { resolution: '1080p', codec: 'h264', crf: 18, fps: null, loudness: 'file', format: 'mp4' } },
];

/** The name and the one-line description of a profile, in the active language. */
export function profileTitle(id: ProfileId): string {
  return t(`export.profile.${id}.title`);
}

export function profileHint(id: ProfileId): string {
  return t(`export.profile.${id}.hint`);
}

export type SizeChoice = '720p' | '1080p' | '2160p' | '4320p' | '1080x1920';
export type QualityChoice = 'light' | 'good' | 'max';
export type FpsChoice = 'same' | '24' | '25' | '30' | '60';

export const QUALITY_CRF: Record<QualityChoice, number> = { light: 23, good: 18, max: 14 };

export interface CustomChoice {
  size: SizeChoice;
  fps: FpsChoice;
  quality: QualityChoice;
  codec: 'h264' | 'hevc';
  format: FormatId;
  hdr?: boolean;
  smooth?: boolean;
}

export const DEFAULT_CUSTOM: CustomChoice = { size: '1080p', fps: 'same', quality: 'good', codec: 'h264', format: 'mp4', hdr: false, smooth: false };

export function settingsFor(id: ProfileId, custom: CustomChoice): ExportSettings {
  if (id === 'custom') {
    return { resolution: custom.size, codec: custom.codec, crf: QUALITY_CRF[custom.quality], fps: custom.fps === 'same' ? null : Number(custom.fps), loudness: 'file', format: custom.format, hdr: custom.hdr && custom.codec === 'hevc' && KEEPS_VIDEO.includes(custom.format), smoothFps: custom.fps !== 'same' && custom.smooth === true ? true : undefined };
  }
  return (PROFILES.find((p) => p.id === id) ?? PROFILES[0]!).settings;
}

/** "1080x1920" -> { width: 1080, height: 1920 }; named sizes at 16:9 (the server keeps the canvas of the project: a vertical film at 1080p is 1080 x 1920). */
export function dimensions(resolution: string): { width: number; height: number } {
  switch (resolution) {
    case '720p':
      return { width: 1280, height: 720 };
    case '2160p':
      return { width: 3840, height: 2160 };
    case '4320p':
      return { width: 7680, height: 4320 };
    case '1080p':
      return { width: 1920, height: 1080 };
    default: {
      const [w, h] = resolution.split('x').map(Number);
      return { width: w ?? 1920, height: h ?? 1080 };
    }
  }
}

export function isVertical(resolution: string): boolean {
  const { width, height } = dimensions(resolution);
  return height > width;
}

/** The file has another shape than the film (a vertical video of a wide film): the picture has to be cut. */
export function changesShape(settings: ExportSettings, film: Project): boolean {
  return isVertical(settings.resolution) !== film.output.height > film.output.width;
}

/** The export as `render.start` takes it. `canSmooth`: the model that draws the missing frames is there. */
export function renderParams(film: Project, out: string, settings: ExportSettings, with_: { hw: 'auto' | null; reframe: ReframeMode; canSmooth: boolean }): Record<string, unknown> {
  return { project: film, out, resolution: settings.resolution, hw: with_.hw, codec: settings.codec, crf: settings.crf, fps: settings.fps, loudness: settings.loudness, format: settings.format, hdr: settings.hdr === true, reframe: changesShape(settings, film) ? with_.reframe : undefined, smoothFps: settings.smoothFps === true && with_.canSmooth };
}

/** Name the exported file suggests: "Mi película (vertical)", "Mi película (pequeño)". Never a codec name. */
export function suffixFor(id: ProfileId): string {
  return id === 'mobile' ? ' (vertical)' : id === 'youtube' ? ' (4K)' : id === 'small' ? ` (${t('export.suffix.small')})` : '';
}

/** File extension of a format (without the dot). */
export function extensionOf(format: FormatId): string {
  return FORMATS.find((f) => f.id === format)?.extension ?? 'mp4';
}
