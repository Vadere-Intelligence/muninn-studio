import { spawnSync } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import path from 'node:path';

export interface Probe {
  duration: number;
  video: { codec: string; width: number; height: number; fps: number; frames?: number } | null;
  audio: { codec: string; channels: number; sampleRate: number } | null;
  streams: { type: string; codec: string }[];
  size: number;
  raw: any;
}

export function probe(file: string): Probe {
  const r = spawnSync('ffprobe', ['-v', 'error', '-show_streams', '-show_format', '-show_chapters', '-of', 'json', file], { encoding: 'utf8', maxBuffer: 64 << 20 });
  if (r.status !== 0) {
    throw new Error(`ffprobe failed for ${file}: ${r.stderr}`);
  }
  const j = JSON.parse(r.stdout);
  const streams: any[] = j.streams ?? [];
  const v = streams.find((s) => s.codec_type === 'video');
  const a = streams.find((s) => s.codec_type === 'audio');
  const [n, d] = String(v?.avg_frame_rate ?? v?.r_frame_rate ?? '0/1').split('/').map(Number);
  return {
    duration: Number(j.format?.duration ?? v?.duration ?? 0),
    video: v ? { codec: v.codec_name, width: v.width, height: v.height, fps: d ? n / d : 0, frames: v.nb_frames ? Number(v.nb_frames) : undefined } : null,
    audio: a ? { codec: a.codec_name, channels: a.channels, sampleRate: Number(a.sample_rate) } : null,
    streams: streams.map((s) => ({ type: s.codec_type, codec: s.codec_name })),
    size: Number(j.format?.size ?? 0),
    raw: j,
  };
}

/** What the app calls a song in its lists: the title tag, or the file name without its extension (with a space or not where it has a dash or a low line). */
export function songName(file: string): RegExp {
  const tags: Record<string, string> = probe(file).raw.format?.tags ?? {};
  const name = (tags.title ?? tags.TITLE)?.trim() || path.basename(file).replace(/\.[^.]+$/, '');
  return new RegExp(`^${name.split(/[\s_-]+/).map((w) => w.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('[\\s_-]+')}$`);
}

/** Integrated loudness (LUFS) of a file with EBU R128, or null when it has no audio. */
export function loudness(file: string): number | null {
  const r = spawnSync('ffmpeg', ['-hide_banner', '-nostats', '-i', file, '-vn', '-af', 'ebur128=framelog=quiet', '-f', 'null', '-'], { encoding: 'utf8', maxBuffer: 64 << 20 });
  const m = /I:\s+(-?[\d.]+) LUFS/.exec(r.stderr);
  return m ? Number(m[1]) : null;
}

export interface FrameStats {
  width: number;
  height: number;
  /** RGB bytes, width*height*3. */
  rgb: Buffer;
  meanLuma: number;
  stdLuma: number;
  mean: [number, number, number];
}

/** Decodes one frame at `seconds`, scaled down to `width` px wide, and computes simple colour statistics. Optionally saves a PNG. */
export function frameAt(file: string, seconds: number, opts: { width?: number; png?: string } = {}): FrameStats {
  const width = opts.width ?? 96;
  if (opts.png) {
    mkdirSync(path.dirname(opts.png), { recursive: true });
    spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', String(Math.max(0, seconds)), '-i', file, '-frames:v', '1', opts.png]);
  }
  const size = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height', '-of', 'csv=p=0', file], { encoding: 'utf8' });
  const [w0, h0] = size.stdout.trim().split(',').map(Number);
  const height = Math.max(2, Math.round((width * (h0 || 9)) / (w0 || 16) / 2) * 2);
  const r = spawnSync('ffmpeg', ['-v', 'error', '-ss', String(Math.max(0, seconds)), '-i', file, '-frames:v', '1', '-vf', `scale=${width}:${height}`, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], { maxBuffer: 16 << 20 });
  const rgb = r.stdout as Buffer;
  if (rgb.length < width * height * 3) {
    throw new Error(`could not decode a frame of ${file} at ${seconds}s`);
  }
  return stats(rgb, width, height);
}

export function stats(rgb: Buffer, width: number, height: number): FrameStats {
  const n = width * height;
  let sr = 0;
  let sg = 0;
  let sb = 0;
  let sl = 0;
  let sl2 = 0;
  for (let i = 0; i < n; i++) {
    const r = rgb[i * 3];
    const g = rgb[i * 3 + 1];
    const b = rgb[i * 3 + 2];
    const l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
    sr += r;
    sg += g;
    sb += b;
    sl += l;
    sl2 += l * l;
  }
  const meanLuma = sl / n;
  return { width, height, rgb, meanLuma, stdLuma: Math.sqrt(Math.max(0, sl2 / n - meanLuma * meanLuma)), mean: [sr / n, sg / n, sb / n] };
}

/** Mean absolute RGB difference (0-255) between two frames of the same size, optionally in a region given as fractions of the frame. */
export function frameDiff(a: FrameStats, b: FrameStats, region?: { x: number; y: number; w: number; h: number }): number {
  const x0 = Math.floor((region?.x ?? 0) * a.width);
  const y0 = Math.floor((region?.y ?? 0) * a.height);
  const x1 = Math.ceil(((region?.x ?? 0) + (region?.w ?? 1)) * a.width);
  const y1 = Math.ceil(((region?.y ?? 0) + (region?.h ?? 1)) * a.height);
  let sum = 0;
  let count = 0;
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      const i = (y * a.width + x) * 3;
      sum += Math.abs(a.rgb[i] - b.rgb[i]) + Math.abs(a.rgb[i + 1] - b.rgb[i + 1]) + Math.abs(a.rgb[i + 2] - b.rgb[i + 2]);
      count += 3;
    }
  }
  return count === 0 ? 0 : sum / count;
}

/** Fraction of pixels whose colour is close to `rgb` (distance in RGB space). */
export function fractionNear(f: FrameStats, rgb: [number, number, number], distance = 60): number {
  let hit = 0;
  const n = f.width * f.height;
  for (let i = 0; i < n; i++) {
    const d = Math.hypot(f.rgb[i * 3] - rgb[0], f.rgb[i * 3 + 1] - rgb[1], f.rgb[i * 3 + 2] - rgb[2]);
    if (d < distance) {
      hit++;
    }
  }
  return hit / n;
}

/** Average colourfulness (max-min of the channels) of a frame: 0 for a grey picture. */
export function saturation(f: FrameStats): number {
  let sum = 0;
  const n = f.width * f.height;
  for (let i = 0; i < n; i++) {
    const r = f.rgb[i * 3];
    const g = f.rgb[i * 3 + 1];
    const b = f.rgb[i * 3 + 2];
    sum += Math.max(r, g, b) - Math.min(r, g, b);
  }
  return sum / n;
}

export function run(cmd: string, args: string[]): { status: number; stdout: string; stderr: string } {
  const r = spawnSync(cmd, args, { encoding: 'utf8', maxBuffer: 64 << 20 });
  return { status: r.status ?? -1, stdout: r.stdout, stderr: r.stderr };
}
