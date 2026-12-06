#!/usr/bin/env node
// Review helper: a photo with each particle style over it (the real exporter), as a contact sheet.
//   node renderer/scripts/particle-sheet.mjs <photo> <out.png> [--size 480x270] [--cols 4] [--t 3.2]
import { spawnSync } from 'node:child_process';
import { mkdirSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const args = process.argv.slice(2);
const flag = (name, fallback) => {
  const i = args.indexOf(`--${name}`);
  if (i < 0) {
    return fallback;
  }
  const v = args[i + 1];
  args.splice(i, 2);
  return v;
};
const [W, H] = flag('size', '480x270').split('x').map(Number);
const cols = Number(flag('cols', '4'));
const at = Number(flag('t', '3.2'));
const [photo, out] = args;
const styles = ['snow', 'rain', 'confetti', 'sparks', 'bubbles', 'petals', 'dust', 'hearts'];
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `partsheet-${process.pid}`);
mkdirSync(work, { recursive: true });
const png = path.join(work, 'photo.png');
spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', photo, '-vf', 'scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720', '-frames:v', '1', png]);
const fps = 25;
const item = (id, style) => ({
  id, kind: 'particles', source: `particles:${style}`, sourceWidth: 0, sourceHeight: 0, in: 0, hdr: false, anchor: 'time', start: 0, duration: 8, x: 0.5, y: 0.5, width: 1, aspect: 0, rotation: 0, opacity: 1,
  fit: 'cover', focusX: 0.5, focusY: 0.5, zoom: 1, radius: 0, mask: { shape: 'rect', feather: 0 }, border: 0, borderColor: '#ffffff', shadow: 0,
  key: { mode: 'none', color: '#00ff00', tolerance: 0.3, softness: 0.1, spill: 0, invert: false }, blend: 'normal', animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' },
  particles: { style, density: 0.5, speed: 1, size: 1.4, color: null, seed: 3 },
});
const clips = styles.map((s, i) => ({ id: `c${i}`, kind: 'photo', asset: png, assetWidth: 1280, assetHeight: 720, startFrame: i * 100, frames: 100, fit: 'cover', kenBurns: null }));
const overlays = styles.map((s, i) => ({ id: `o${i}`, startFrame: i * 100, frames: 100, asset: '', assetWidth: 0, assetHeight: 0, item: item(`o${i}`, s) }));
const plan = { version: 1, filmId: 'psheet', width: W, height: H, fps: { num: fps, den: 1 }, totalFrames: styles.length * 100, duration: styles.length * 4, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [], overlays };
const planPath = path.join(work, 'plan.json');
writeFileSync(planPath, JSON.stringify(plan));
const frames = styles.map((_, i) => i * 100 + Math.round(at * fps));
const run = spawnSync(path.join(here, '..', 'bin', 'muninn-renderer.mjs'), ['--plan', planPath, '--frames', frames.join(','), '--frames-dir', work], { stdio: 'inherit' });
if (run.status !== 0) {
  process.exit(run.status ?? 1);
}
const inputs = [];
frames.forEach((f) => inputs.push('-i', path.join(work, `f${String(f).padStart(6, '0')}.png`)));
const layout = frames.map((_, i) => `${(i % cols) * W}_${Math.floor(i / cols) * H}`).join('|');
const m = spawnSync('ffmpeg', ['-v', 'error', '-y', ...inputs, '-filter_complex', `${frames.map((_, i) => `[${i}:v]`).join('')}xstack=inputs=${frames.length}:layout=${layout}[o]`, '-map', '[o]', '-frames:v', '1', out]);
if (m.status !== 0) {
  throw new Error(String(m.stderr));
}
rmSync(work, { recursive: true, force: true });
console.log(`wrote ${out}`);
