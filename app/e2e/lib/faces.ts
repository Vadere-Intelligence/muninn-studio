import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, symlinkSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { libraryDir } from './env';

/** The face video of the review material (people walking and turning); override with E2E_FACE_VIDEO. Specs that need it skip when it is missing. */
export const FACE_VIDEO = process.env.E2E_FACE_VIDEO ?? path.join(os.homedir(), 'projects', 'muninn-review', 'face-test', 'haaland-360.mp4');

/** A wide video of two people walking (square, so it needs a crop in a vertical film); override with E2E_WIDE_VIDEO. */
export const WIDE_VIDEO = process.env.E2E_WIDE_VIDEO ?? path.join(os.homedir(), 'projects', 'muninn-review', 'face-test', 'harris-biden-480.mp4');

/** The photo of a person of the sample library (Wikimedia Commons, CC0). The library made with ffmpeg (ci-library.sh) has nobody in it. */
export const FACE_PHOTO = path.join(libraryDir, 'photos', 'Smiling_woman_pink_shirt.jpg');
export const NO_FACE_PHOTO = 'the sample library has no photo of a person here (Smiling_woman_pink_shirt.jpg)';

export const hasFacePhoto = (): boolean => existsSync(FACE_PHOTO);
export const hasFaceVideo = (): boolean => existsSync(FACE_VIDEO);
export const hasWideVideo = (): boolean => existsSync(WIDE_VIDEO);

/** Gray pixels of a crop of a frame of a video or photo: the picture is first scaled to `scale` (w:h) and a box (px) is cut from it. */
function grayCrop(file: string, seconds: number | null, scale: [number, number], box: { x: number; y: number; w: number; h: number }): Buffer {
  const vf = `scale=${scale[0]}:${scale[1]},crop=${box.w}:${box.h}:${box.x}:${box.y},format=gray`;
  const args = ['-v', 'error', ...(seconds === null ? [] : ['-ss', String(Math.max(0, seconds))]), '-i', file, '-frames:v', '1', '-vf', vf, '-f', 'rawvideo', '-'];
  const r = spawnSync('ffmpeg', args, { maxBuffer: 1 << 26 });
  if (r.status !== 0 || (r.stdout as Buffer).length < box.w * box.h) {
    throw new Error(`could not cut a crop of ${file}: ${String(r.stderr)}`);
  }
  return r.stdout as Buffer;
}

/** Standard deviation of the gray values: how much detail there is. */
export function detail(gray: Buffer): number {
  let sum = 0;
  for (const v of gray) {
    sum += v;
  }
  const mean = sum / gray.length;
  let sq = 0;
  for (const v of gray) {
    sq += (v - mean) * (v - mean);
  }
  return Math.sqrt(sq / gray.length);
}

export interface FaceCompare {
  /** Detail inside the face box of the exported film, and of the same box of the source picture. */
  exported: number;
  source: number;
}

/**
 * Cuts the box of a face from the exported film and from the source (same size): a face that was hidden has much less detail in the film.
 * The source picture sits in the middle of the frame, scaled to the frame's height (the whole picture over a blurred backdrop).
 * `face` is `[cx, cy, rx, ry]` as fractions of the source picture.
 */
export function compareFace(film: string, filmAt: number, outW: number, outH: number, source: string, sourceAt: number | null, sourceAspect: number, face: number[]): FaceCompare {
  const shownW = Math.round(outH * sourceAspect);
  const x0 = Math.round((outW - shownW) / 2);
  const w = Math.max(8, Math.round(face[2]! * shownW * 1.4)) & ~1;
  const h = Math.max(8, Math.round(face[3]! * outH * 1.4)) & ~1;
  const cx = face[0]! * shownW;
  const cy = face[1]! * outH;
  const box = { x: Math.max(0, Math.round(cx - w / 2)), y: Math.max(0, Math.round(cy - h / 2)), w, h };
  const inFilm = grayCrop(film, filmAt, [outW, outH], { ...box, x: box.x + x0 });
  const inSource = grayCrop(source, sourceAt, [shownW, outH], box);
  return { exported: detail(inFilm), source: detail(inSource) };
}

/** A wide picture (16:9-ish) with a person on the left third and flat magenta on the rest: a centred crop of it shows nothing but magenta. */
export function wideLeftPhoto(dir: string): string {
  mkdirSync(dir, { recursive: true });
  const out = path.join(dir, 'wide-left.jpg');
  if (!existsSync(out)) {
    const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', FACE_PHOTO, '-vf', 'scale=-2:720,pad=1440:720:0:0:color=magenta', '-frames:v', '1', '-q:v', '3', out]);
    if (r.status !== 0) {
      throw new Error(`could not make the wide photo: ${String(r.stderr)}`);
    }
  }
  return out;
}

/** A folder of media for a spec: links to the given files. */
export function folderWith(dir: string, files: string[]): string {
  mkdirSync(dir, { recursive: true });
  for (const f of files) {
    const dest = path.join(dir, path.basename(f));
    if (!existsSync(dest)) {
      try {
        symlinkSync(f, dest);
      } catch {
        copyFileSync(f, dest);
      }
    }
  }
  return dir;
}
