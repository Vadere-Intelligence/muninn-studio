import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { libraryDir, mediaDir } from './env';

/**
 * A trip shot by three phones whose clocks disagree: real small JPEGs with the camera, the date and the position written in EXIF.
 *  - «Apple iPhone 14» has the right time and the most photos (the reference): 12 scenes and 3 of its own;
 *  - «Google Pixel 8» saw the same 12 scenes (a slightly cropped, brighter version) a few seconds apart, but its clock is two hours behind: 2 of its own;
 *  - «Samsung SM-G991B» saw 6 of the scenes with a clock one hour ahead: 2 of its own.
 */
export interface MultiDeviceMedia {
  folder: string;
  /** Photos in the folder. */
  count: number;
  /** The wall-clock time of every scene on the right clock (ISO, no zone). */
  firstScene: string;
}

export const PHONES = {
  apple: { make: 'Apple', model: 'iPhone 14', name: 'Apple iPhone 14', key: 'apple|iphone 14' },
  google: { make: 'Google', model: 'Pixel 8', name: 'Google Pixel 8', key: 'google|pixel 8' },
  samsung: { make: 'samsung', model: 'SM-G991B', name: 'Samsung SM-G991B', key: 'samsung|sm-g991b' },
} as const;

const LISBON = { lat: 38.7223, lon: -9.1393 };
const two = (n: number): string => String(n).padStart(2, '0');

function ff(args: string[]): void {
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', ...args], { encoding: 'utf8' });
  if (r.status !== 0) {
    throw new Error(`ffmpeg ${args.join(' ')} failed: ${r.stderr}`);
  }
}

function dms(value: number): string {
  const v = Math.abs(value);
  const d = Math.floor(v);
  const m = Math.floor((v - d) * 60);
  const s = Math.round(((v - d) * 60 - m) * 60 * 100);
  return `${d}/1 ${m}/1 ${s}/100`;
}

function stamp(when: Date): string {
  return `${when.getUTCFullYear()}:${two(when.getUTCMonth() + 1)}:${two(when.getUTCDate())} ${two(when.getUTCHours())}:${two(when.getUTCMinutes())}:${two(when.getUTCSeconds())}`;
}

function writeExif(file: string, when: Date, phone: { make: string; model: string }, gps: { lat: number; lon: number }): void {
  const s = stamp(when);
  const r = spawnSync(
    'exiv2',
    [
      '-q',
      `-Mset Exif.Image.Make ${phone.make}`,
      `-Mset Exif.Image.Model ${phone.model}`,
      `-Mset Exif.Photo.DateTimeOriginal ${s}`,
      `-Mset Exif.Image.DateTime ${s}`,
      `-Mset Exif.GPSInfo.GPSLatitudeRef ${gps.lat < 0 ? 'S' : 'N'}`,
      `-Mset Exif.GPSInfo.GPSLatitude ${dms(gps.lat)}`,
      `-Mset Exif.GPSInfo.GPSLongitudeRef ${gps.lon < 0 ? 'W' : 'E'}`,
      `-Mset Exif.GPSInfo.GPSLongitude ${dms(gps.lon)}`,
      file,
    ],
    { encoding: 'utf8' },
  );
  if (r.status !== 0) {
    throw new Error(`exiv2 failed on ${file}: ${r.stderr}`);
  }
}

/** Landscapes and city views without people (the face models would not matter here, but the cards look better), small copies made once. */
function sources(dir: string): string[] {
  const all = readdirSync(path.join(libraryDir, 'photos'))
    .filter((f) => /\.jpe?g$/i.test(f) && !/group|family|child|man_|smiling|tourists|street|birthday|market|fishmonger|laotian|himba|picnic|woman/i.test(f))
    .sort();
  mkdirSync(dir, { recursive: true });
  const out: string[] = [];
  for (const [i, f] of all.slice(0, 24).entries()) {
    const small = path.join(dir, `src-${two(i)}.jpg`);
    if (!existsSync(small)) {
      ff(['-i', path.join(libraryDir, 'photos', f), '-vf', 'scale=960:-2', '-q:v', '4', small]);
    }
    out.push(small);
  }
  return out;
}

/** The same picture as another phone would have taken it: a little closer, a little brighter. */
function variant(src: string, dest: string): void {
  ff(['-i', src, '-vf', 'crop=iw*0.9:ih*0.9,eq=brightness=0.04:saturation=1.08,scale=960:-2', '-q:v', '4', dest]);
}

export function ensureMultiDeviceMedia(): MultiDeviceMedia {
  const root = path.join(mediaDir, 'multi-device');
  const folder = path.join(root, 'trip');
  const srcs = sources(path.join(root, 'src'));
  if (srcs.length < 19) {
    throw new Error(`the sample library has only ${srcs.length} usable photos in ${libraryDir}`);
  }

  const mark = path.join(folder, '.done-v1');
  const day = Date.UTC(2026, 6, 14, 9, 0, 0);
  if (!existsSync(mark)) {
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(folder, { recursive: true });
    const gps = (k: number): { lat: number; lon: number } => ({ lat: LISBON.lat + k * 0.0007, lon: LISBON.lon + k * 0.0005 });
    for (let k = 0; k < 12; k++) {
      const truth = day + k * 35 * 60_000;
      const a = path.join(folder, `apple-${two(k)}.jpg`);
      copyFileSync(srcs[k]!, a);
      writeExif(a, new Date(truth), PHONES.apple, gps(k));
      // the Pixel's clock is two hours behind and its owner pressed the button a few seconds later
      const g = path.join(folder, `pixel-${two(k)}.jpg`);
      variant(srcs[k]!, g);
      writeExif(g, new Date(truth + (k % 4) * 9_000 + 6_000 - 2 * 3_600_000), PHONES.google, { lat: gps(k).lat + 0.0001, lon: gps(k).lon });
      if (k < 6) {
        // the Samsung's clock is an hour ahead
        const s = path.join(folder, `galaxy-${two(k)}.jpg`);
        variant(srcs[k]!, s);
        writeExif(s, new Date(truth + (k % 3) * 11_000 + 3_000 + 3_600_000), PHONES.samsung, { lat: gps(k).lat, lon: gps(k).lon + 0.0001 });
      }
    }

    // photos only one phone took
    for (let i = 0; i < 3; i++) {
      const a = path.join(folder, `apple-solo-${i}.jpg`);
      copyFileSync(srcs[12 + i]!, a);
      writeExif(a, new Date(day + (14 + i) * 35 * 60_000), PHONES.apple, gps(14 + i));
    }

    for (let i = 0; i < 2; i++) {
      const g = path.join(folder, `pixel-solo-${i}.jpg`);
      variant(srcs[15 + i]!, g);
      writeExif(g, new Date(day + (14 + i) * 35 * 60_000 + 77_000 - 2 * 3_600_000), PHONES.google, gps(14 + i));
      const s = path.join(folder, `galaxy-solo-${i}.jpg`);
      variant(srcs[17 + i]!, s);
      writeExif(s, new Date(day + (14 + i) * 35 * 60_000 + 41_000 + 3_600_000), PHONES.samsung, gps(14 + i));
    }

    writeFileSync(mark, '');
  }

  const count = readdirSync(folder).filter((f) => f.endsWith('.jpg')).length;
  return { folder, count, firstScene: new Date(day).toISOString().slice(0, 19) };
}
