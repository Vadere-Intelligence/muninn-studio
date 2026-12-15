// Draws every icon of the app from the official SVG files of docs/brand/svg and writes them to app/build/icons:
//   linux/<n>x<n>.png  AppImage, the launcher Muninn writes under ~/.local/share/icons, and the window icon (not on Windows: Muninn.exe's)
//   icon.ico           Windows: Muninn.exe, the NSIS installer and uninstaller, the shortcuts
//   icon.icns          macOS: Muninn.app and the DMG volume
// Run after changing the brand files: node scripts/make-icons.mjs (or with --check: writes nothing, fails when a file is out of date).
// The renderer is WebAssembly pinned to one version, so the same SVG gives the same bytes on every OS (app/test/icons.test.ts relies on it).
import { mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const brand = path.join(root, 'docs', 'brand', 'svg');
export const iconsDir = path.join(root, 'app', 'build', 'icons');

/** The sizes of the hicolor icon theme. 512 is its largest: bigger folders are not looked up. */
export const LINUX_SIZES = [16, 22, 24, 32, 48, 64, 96, 128, 192, 256, 512];
/** 20 and 40 are the small and the normal icon of Windows at 125 %. 256 is the largest an .ico holds. */
const ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256];

/** «Negro cine», the dark background of the brand. */
const BASE = '#0A0C11';

/**
 * Brandbook, page 4: 16 to 32 px, head and strip without holes nor eye; 48 to 64 px, three windows; from 128 px, the whole isotype.
 * The sizes between two of those take the simpler drawing. `width` is the part of the icon the drawing takes, as in the kit's own icons.
 */
function variant(size) {
  if (size < 48) {
    return { file: 'icono-micro-oscuro.svg', width: 0.82 };
  }
  return size < 128 ? { file: 'icono-medio-oscuro.svg', width: 0.82 } : { file: 'isotipo-oscuro.svg', width: 0.76 };
}

/** The icon of one size as SVG: the rounded base of the kit's app icons and the official drawing, untouched, centred on it. */
export function iconSvg(size) {
  const { file, width } = variant(size);
  const svg = readFileSync(path.join(brand, file), 'utf8');
  const [, w, h] = svg.match(/viewBox="0 0 ([\d.]+) ([\d.]+)"/).map(Number);
  const inner = svg.slice(svg.indexOf('>') + 1, svg.lastIndexOf('</svg>'));
  const k = (1024 * width) / Math.max(w, h);
  const move = `translate(${(1024 - w * k) / 2} ${(1024 - h * k) / 2}) scale(${k})`;
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 1024 1024"><rect width="1024" height="1024" rx="192" fill="${BASE}"/><g transform="${move}">${inner}</g></svg>`;
}

let resvg;
async function draw(size) {
  if (!resvg) {
    const require = createRequire(path.join(root, 'app', 'package.json'));
    const lib = require('@resvg/resvg-wasm');
    await lib.initWasm(readFileSync(require.resolve('@resvg/resvg-wasm/index_bg.wasm')));
    resvg = lib.Resvg;
  }
  const image = new resvg(iconSvg(size)).render();
  return { size, png: Buffer.from(image.asPng()), rgba: Buffer.from(image.pixels) };
}

/** Windows icon: a directory and one PNG per size. */
function ico(images) {
  const head = Buffer.alloc(6 + 16 * images.length);
  head.writeUInt16LE(1, 2);
  head.writeUInt16LE(images.length, 4);
  let offset = head.length;
  images.forEach(({ size, png }, i) => {
    const at = 6 + 16 * i;
    head.writeUInt8(size % 256, at); // 256 is written as 0
    head.writeUInt8(size % 256, at + 1);
    head.writeUInt16LE(1, at + 4);
    head.writeUInt16LE(32, at + 6);
    head.writeUInt32LE(png.length, at + 8);
    head.writeUInt32LE(offset, at + 12);
    offset += png.length;
  });
  return Buffer.concat([head, ...images.map((i) => i.png)]);
}

/** One colour channel in the run-length coding of .icns: 0–127, n+1 bytes as they are; 128–255, the next byte n-125 times. */
function packChannel(bytes) {
  const out = [];
  const runAt = (i) => {
    let n = 1;
    while (n < 130 && i + n < bytes.length && bytes[i + n] === bytes[i]) {
      n += 1;
    }
    return n;
  };
  for (let i = 0; i < bytes.length; ) {
    const run = runAt(i);
    if (run >= 3) {
      out.push(run + 125, bytes[i]);
      i += run;
      continue;
    }
    const start = i;
    while (i < bytes.length && i - start < 128 && runAt(i) < 3) {
      i += 1;
    }
    out.push(i - start - 1, ...bytes.subarray(start, i));
  }
  return Buffer.from(out);
}

/** The 16 and 32 px entries of .icns are ARGB: macOS garbles a PNG there (what the first icon.icns of the kit had). */
function argb({ rgba }) {
  const pixels = rgba.length / 4;
  const channel = (c) =>
    packChannel(
      Uint8Array.from({ length: pixels }, (_, i) => {
        const a = rgba[4 * i + 3];
        // the renderer premultiplies; .icns wants the plain colour
        return c === 3 ? a : a === 0 ? 0 : Math.min(255, Math.round((rgba[4 * i + c] * 255) / a));
      }),
    );
  return Buffer.concat([Buffer.from('ARGB'), channel(3), channel(0), channel(1), channel(2)]);
}

/** macOS icon, with the entries `iconutil` writes: each size in points, plain and @2x. */
function icns(of) {
  const entries = [
    ['ic04', argb(of(16))],
    ['ic05', argb(of(32))],
    ['ic11', of(32).png], // 16@2x
    ['ic12', of(64).png], // 32@2x
    ['ic07', of(128).png],
    ['ic13', of(256).png], // 128@2x
    ['ic08', of(256).png],
    ['ic14', of(512).png], // 256@2x
    ['ic09', of(512).png],
    ['ic10', of(1024).png], // 512@2x
  ];
  const chunk = (type, data) => {
    const head = Buffer.alloc(8);
    head.write(type, 'latin1');
    head.writeUInt32BE(8 + data.length, 4);
    return Buffer.concat([head, data]);
  };
  return chunk('icns', Buffer.concat(entries.map(([type, data]) => chunk(type, data))));
}

/** Every icon file, by its path inside app/build/icons. */
export async function makeIcons() {
  const images = new Map();
  for (const size of new Set([...LINUX_SIZES, ...ICO_SIZES, 1024])) {
    images.set(size, await draw(size));
  }
  const of = (size) => images.get(size);
  return new Map([
    ...LINUX_SIZES.map((size) => [`linux/${size}x${size}.png`, of(size).png]),
    ['icon.ico', ico(ICO_SIZES.map(of))],
    ['icon.icns', icns(of)],
  ]);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const check = process.argv.includes('--check');
  const files = await makeIcons();
  if (!check) {
    rmSync(path.join(iconsDir, 'linux'), { recursive: true, force: true });
    mkdirSync(path.join(iconsDir, 'linux'), { recursive: true });
  }
  const stale = [];
  for (const [rel, data] of files) {
    const file = path.join(iconsDir, rel);
    if (!check) {
      writeFileSync(file, data);
      console.log(`${rel} (${data.length} bytes)`);
    } else if (!readdirSync(path.dirname(file)).includes(path.basename(file)) || !readFileSync(file).equals(data)) {
      stale.push(rel);
    }
  }
  if (stale.length > 0) {
    console.error(`Out of date, run node scripts/make-icons.mjs: ${stale.join(', ')}`);
    process.exit(1);
  }
}
