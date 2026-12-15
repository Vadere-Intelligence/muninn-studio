// A very big photo with detail of one pixel that can be told by measuring it: every cell of CELL pixels has a patch of lines one pixel wide (upright,
// lying down and a chequerboard) and its own column and row written in big digits, over soft colours with a little noise. Nothing of it can survive
// a reduction, so a picture that shows the lines at full contrast shows every pixel of the photo.
// Usage: node app/scripts/make-big-photo.mjs out.jpg [--size 16320x12240] [--orientation 6]
// The size is the one the person sees; with --orientation 6 (or 3, 8) the file holds the picture turned and says so in its EXIF data, as phones do.
import { spawn } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

export const CELL = 1024;
/** Where the patches are inside a cell: their corner and their side. */
export const PATCHES = { upright: [128, 128], lying: [448, 128], chequer: [768, 128], side: 192 };
const DIGITS = ['111101101101111', '010110010010111', '111001111100111', '111001111001111', '101101111001001', '111100111001111', '111100111101111', '111001001001001', '111101111101111', '111101111001111'];
/** The digits: 3 x 5 blocks of this many pixels, in the lower half of the cell. */
const BLOCK = 24;

function digitAt(n, x, y) {
  const c = Math.floor(x / BLOCK);
  const r = Math.floor(y / BLOCK);
  return c >= 0 && c < 3 && r >= 0 && r < 5 && DIGITS[n][r * 3 + c] === '1';
}

/** Whether the pixel (x, y) of the photo is black (0), white (1) or background (-1). */
export function markAt(x, y) {
  const cx = x % CELL;
  const cy = y % CELL;
  for (const [name, at] of [['upright', PATCHES.upright], ['lying', PATCHES.lying], ['chequer', PATCHES.chequer]]) {
    const px = cx - at[0];
    const py = cy - at[1];
    if (px >= 0 && py >= 0 && px < PATCHES.side && py < PATCHES.side) {
      return name === 'upright' ? px & 1 : name === 'lying' ? py & 1 : (px + py) & 1;
    }
  }
  const col = Math.floor(x / CELL);
  const row = Math.floor(y / CELL);
  const ty = cy - 520;
  if (ty >= 0 && ty < 5 * BLOCK) {
    const text = [Math.floor(col / 10), col % 10, -1, Math.floor(row / 10), row % 10];
    for (let i = 0; i < text.length; i++) {
      if (text[i] >= 0 && digitAt(text[i], cx - 200 - i * 4 * BLOCK, ty)) {
        return 1;
      }
    }
  }
  return -1;
}

/** The colour of the background there, without its noise (up to 7 levels). */
export const backgroundAt = (x, y, width, height) => [70 + (110 * x) / width, 90 + (80 * y) / height, 130 - (60 * x) / width];

function exif(orientation) {
  const tiff = Buffer.from([0x4d, 0x4d, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0]);
  const body = Buffer.concat([Buffer.from('Exif\0\0', 'latin1'), tiff]);
  return Buffer.concat([Buffer.from([0xff, 0xe1, (body.length + 2) >> 8, (body.length + 2) & 255]), body]);
}

export async function makeBigPhoto(out, { width = 16320, height = 12240, orientation = 1, quality = 2, ffmpeg = 'ffmpeg' } = {}) {
  const swap = orientation === 6 || orientation === 8;
  const [w, h] = swap ? [height, width] : [width, height];
  // ffmpeg asks for several times the picture in one piece and gives up over about 100 Mpx; cjpeg (libjpeg-turbo) takes it row by row
  const child =
    w * h > 100e6
      ? spawn('cjpeg', ['-quality', '95', '-sample', '1x1', '-outfile', out], { stdio: ['pipe', 'inherit', 'inherit'] })
      : spawn(ffmpeg, ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', `${w}x${h}`, '-i', '-', '-frames:v', '1', '-pix_fmt', 'yuvj444p', '-q:v', String(quality), out], { stdio: ['pipe', 'inherit', 'inherit'] });
  if (w * h > 100e6) {
    child.stdin.write(`P6\n${w} ${h}\n255\n`);
  }
  const done = new Promise((resolve, reject) => child.on('close', (code) => (code === 0 ? resolve() : reject(new Error(`the encoder ended with ${code}`)))).on('error', reject));
  let seed = 7;
  for (let y = 0; y < h; y++) {
    const row = Buffer.allocUnsafe(w * 3);
    for (let x = 0; x < w; x++) {
      // from the pixel of the file to the pixel the person sees
      const ux = orientation === 6 ? width - 1 - y : orientation === 8 ? y : orientation === 3 ? width - 1 - x : x;
      const uy = orientation === 6 ? x : orientation === 8 ? height - 1 - x : orientation === 3 ? height - 1 - y : y;
      const m = markAt(ux, uy);
      const i = x * 3;
      if (m >= 0) {
        row[i] = row[i + 1] = row[i + 2] = m * 255;
      } else {
        seed = (seed * 1103515245 + 12345) & 0x7fffffff;
        const n = ((seed >> 16) & 15) - 7;
        const [r, g, b] = backgroundAt(ux, uy, width, height);
        row[i] = r + n;
        row[i + 1] = g + n;
        row[i + 2] = b + n;
      }
    }
    if (!child.stdin.write(row)) {
      await new Promise((r) => child.stdin.once('drain', r));
    }
  }
  child.stdin.end();
  await done;
  if (orientation !== 1) {
    const file = readFileSync(out);
    writeFileSync(out, Buffer.concat([file.subarray(0, 2), exif(orientation), file.subarray(2)]));
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const opt = (name, fallback) => (process.argv.includes(name) ? process.argv[process.argv.indexOf(name) + 1] : fallback);
  const [width, height] = opt('--size', '16320x12240').split('x').map(Number);
  await makeBigPhoto(process.argv[2], { width, height, orientation: Number(opt('--orientation', '1')) });
}
