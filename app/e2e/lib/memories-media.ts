import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { libraryDir, mediaDir } from './env';

/**
 * The library «Recuerdos» is tried on: real small JPEGs with the date and GPS written in EXIF, as a phone writes them.
 *  - 24 photos at home (Oviedo) over two years, so the library has a home;
 *  - a 5-day trip to Lisbon (15 photos);
 *  - a big day at home (34 photos on 14 June 2025: the one the test tags as a wedding);
 *  - a summer (40 photos, 3 June to 28 August 2025);
 *  - this week last year (18 photos): that one depends on today, so it is made again for every run.
 */
export interface MemoriesMedia {
  /** The part that never changes (the analysis cache keeps hitting it). */
  fixed: string;
  /** This week last year. */
  lastYear: string;
}

const OVIEDO = { lat: 43.3603, lon: -5.8448 };
const LISBON = { lat: 38.7223, lon: -9.1393 };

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

const two = (n: number): string => String(n).padStart(2, '0');

function writeExif(file: string, when: Date, gps: { lat: number; lon: number }): void {
  const stamp = `${when.getUTCFullYear()}:${two(when.getUTCMonth() + 1)}:${two(when.getUTCDate())} ${two(when.getUTCHours())}:${two(when.getUTCMinutes())}:00`;
  const r = spawnSync(
    'exiv2',
    [
      '-q',
      `-Mset Exif.Photo.DateTimeOriginal ${stamp}`,
      `-Mset Exif.Image.DateTime ${stamp}`,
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

/** Small copies of the sample photos (landscapes and streets, no people), made once. */
function sources(dir: string): string[] {
  const all = readdirSync(path.join(libraryDir, 'photos'))
    .filter((f) => /\.jpe?g$/i.test(f) && !/group|family|child|man_|smiling|tourists|street|birthday|market|fishmonger|laotian|himba/i.test(f))
    .sort();
  const out: string[] = [];
  mkdirSync(dir, { recursive: true });
  for (const [i, f] of all.slice(0, 24).entries()) {
    const small = path.join(dir, `src-${two(i)}.jpg`);
    if (!existsSync(small)) {
      ff(['-i', path.join(libraryDir, 'photos', f), '-vf', 'scale=960:-2', '-q:v', '4', small]);
    }
    out.push(small);
  }
  return out;
}

interface Shot {
  name: string;
  when: Date;
  gps: { lat: number; lon: number };
}

/** Every shot takes the next source photo of its own set, so a card does not show the same picture four times. */
function make(dir: string, shots: { shot: Shot; src: string }[]): void {
  mkdirSync(dir, { recursive: true });
  for (const { shot, src } of shots) {
    const file = path.join(dir, shot.name);
    copyFileSync(src, file);
    writeExif(file, shot.when, shot.gps);
  }
}

const pick = (srcs: string[], from: number, count: number, i: number): string => srcs[(from + (i % count)) % srcs.length]!;

const at = (y: number, m: number, d: number, h = 12, min = 0): Date => new Date(Date.UTC(y, m - 1, d, h, min));
const jitter = (g: { lat: number; lon: number }, i: number): { lat: number; lon: number } => ({ lat: g.lat + (i % 3) * 0.004, lon: g.lon + (i % 2) * 0.004 });

export function ensureMemoriesMedia(runDir: string): MemoriesMedia {
  const root = path.join(mediaDir, 'memories');
  const fixed = path.join(root, 'fixed');
  const srcs = sources(path.join(root, 'src'));
  const mark = path.join(fixed, '.done-v2');
  if (!existsSync(mark)) {
    rmSync(fixed, { recursive: true, force: true });
    const shots: { shot: Shot; src: string }[] = [];
    for (let i = 0; i < 24; i++) {
      shots.push({ shot: { name: `home-${two(i)}.jpg`, when: new Date(at(2024, 2, 1, 17).getTime() + i * 25 * 86400000), gps: jitter(OVIEDO, i) }, src: pick(srcs, 0, 6, i) });
    }
    for (let i = 0; i < 15; i++) {
      shots.push({ shot: { name: `lisbon-${two(i)}.jpg`, when: at(2025, 5, 10 + Math.floor(i / 3), 9 + (i % 3) * 4), gps: jitter(LISBON, i) }, src: pick(srcs, 6, 8, i) });
    }
    for (let i = 0; i < 34; i++) {
      shots.push({ shot: { name: `wedding-${two(i)}.jpg`, when: at(2025, 6, 14, 11, 0 + i * 17), gps: jitter(OVIEDO, i) }, src: pick(srcs, 14, 8, i) });
    }
    for (let i = 0; i < 40; i++) {
      shots.push({ shot: { name: `summer-${two(i)}.jpg`, when: new Date(at(2025, 6, 3, 18).getTime() + Math.round(i * 2.15 * 86400000)), gps: jitter(OVIEDO, i) }, src: pick(srcs, 8, 12, i) });
    }
    make(fixed, shots);
    writeFileSync(mark, '');
  }

  // this week of last year (Monday to Sunday), whatever day the run is on
  const today = new Date();
  const monday = new Date(Date.UTC(today.getFullYear() - 1, today.getMonth(), today.getDate()));
  monday.setUTCDate(monday.getUTCDate() - ((monday.getUTCDay() + 6) % 7));
  const lastYear = path.join(runDir, 'last-year');
  rmSync(lastYear, { recursive: true, force: true });
  const shots: { shot: Shot; src: string }[] = [];
  for (let i = 0; i < 18; i++) {
    shots.push({ shot: { name: `ago-${two(i)}.jpg`, when: new Date(monday.getTime() + (i % 5) * 86400000 + (9 + (i % 4) * 3) * 3600000), gps: jitter(OVIEDO, i) }, src: pick(srcs, 16, 8, i) });
  }
  make(lastYear, shots);
  return { fixed, lastYear };
}
