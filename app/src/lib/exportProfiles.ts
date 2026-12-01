/** Ready-made settings for the MP4 export. `crf` is the x264-equivalent quality (lower = better); HEVC reaches it with a smaller file. */
export type ProfileId = 'hq' | 'small' | 'mobile' | 'youtube' | 'custom';

export interface ExportSettings {
  /** `720p`, `1080p`, `2160p` or `WIDTHxHEIGHT`. */
  resolution: string;
  codec: 'h264' | 'hevc';
  crf: number;
  /** Frames per second, or null to keep the film's own. */
  fps: number | null;
  loudness: 'file' | 'online';
}

export interface Profile {
  id: ProfileId;
  title: string;
  hint: string;
  settings: ExportSettings;
}

export const PROFILES: Profile[] = [
  { id: 'hq', title: 'Alta calidad', hint: 'Full HD en H.264. Se ve en cualquier tele, móvil u ordenador.', settings: { resolution: '1080p', codec: 'h264', crf: 18, fps: null, loudness: 'file' } },
  { id: 'small', title: 'Más pequeño', hint: 'Full HD en HEVC. Ocupa la mitad, pero hace falta un aparato reciente.', settings: { resolution: '1080p', codec: 'hevc', crf: 20, fps: null, loudness: 'file' } },
  { id: 'mobile', title: 'Para el móvil', hint: 'Vertical 9:16 (1080 × 1920), listo para historias y reels.', settings: { resolution: '1080x1920', codec: 'h264', crf: 20, fps: null, loudness: 'file' } },
  { id: 'youtube', title: 'YouTube 4K', hint: '4K en H.264, con el volumen que usa YouTube.', settings: { resolution: '2160p', codec: 'h264', crf: 16, fps: null, loudness: 'online' } },
  { id: 'custom', title: 'Personalizado', hint: 'Tú eliges el tamaño, los fotogramas y la calidad.', settings: { resolution: '1080p', codec: 'h264', crf: 18, fps: null, loudness: 'file' } },
];

export type SizeChoice = '720p' | '1080p' | '2160p' | '1080x1920';
export type QualityChoice = 'light' | 'good' | 'max';
export type FpsChoice = 'same' | '24' | '25' | '30' | '60';

export const QUALITY_CRF: Record<QualityChoice, number> = { light: 23, good: 18, max: 14 };

export interface CustomChoice {
  size: SizeChoice;
  fps: FpsChoice;
  quality: QualityChoice;
  codec: 'h264' | 'hevc';
}

export const DEFAULT_CUSTOM: CustomChoice = { size: '1080p', fps: 'same', quality: 'good', codec: 'h264' };

export function settingsFor(id: ProfileId, custom: CustomChoice): ExportSettings {
  if (id === 'custom') {
    return { resolution: custom.size, codec: custom.codec, crf: QUALITY_CRF[custom.quality], fps: custom.fps === 'same' ? null : Number(custom.fps), loudness: 'file' };
  }
  return (PROFILES.find((p) => p.id === id) ?? PROFILES[0]!).settings;
}

/** "1080x1920" -> { width: 1080, height: 1920 }; named sizes at 16:9. */
export function dimensions(resolution: string): { width: number; height: number } {
  switch (resolution) {
    case '720p':
      return { width: 1280, height: 720 };
    case '2160p':
      return { width: 3840, height: 2160 };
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

/** Name the exported file suggests: "Mi película (móvil)". */
export function suffixFor(id: ProfileId): string {
  return id === 'mobile' ? ' (vertical)' : id === 'youtube' ? ' (4K)' : id === 'small' ? ' (HEVC)' : '';
}
