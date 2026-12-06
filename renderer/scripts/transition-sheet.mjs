#!/usr/bin/env node
// Review helper: draws transitions at several progress values with the real exporter and writes a contact sheet (one row per transition).
//   node renderer/scripts/transition-sheet.mjs <photoA> <photoB> <out.png> <name,name,...> [--size 320x180] [--steps 5]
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
const [W, H] = flag('size', '320x180').split('x').map(Number);
const steps = Number(flag('steps', '5'));
const [photoA, photoB, out, namesArg] = args;
if (!photoA || !photoB || !out || !namesArg) {
  console.error('usage: transition-sheet.mjs <photoA> <photoB> <out.png> <name,name,...> [--size WxH] [--steps N]');
  process.exit(2);
}
const names = namesArg.split(',');
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `transheet-${process.pid}`);
mkdirSync(work, { recursive: true });
const prep = (src, name) => {
  const png = path.join(work, name);
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', src, '-vf', 'scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720', '-frames:v', '1', png]);
  if (r.status !== 0) {
    throw new Error(String(r.stderr));
  }
  return png;
};
const a = prep(photoA, 'a.png');
const b = prep(photoB, 'b.png');
const FR = 20;
const clips = [];
const transitions = [];
const frames = [];
let start = 0;
names.forEach((name, i) => {
  const ca = { id: `a${i}`, kind: 'photo', asset: a, assetWidth: 1280, assetHeight: 720, startFrame: start, frames: FR + 4, fit: 'cover', kenBurns: null };
  const cb = { id: `b${i}`, kind: 'photo', asset: b, assetWidth: 1280, assetHeight: 720, startFrame: start + 4, frames: FR + 4, fit: 'cover', kenBurns: null };
  clips.push(ca, cb);
  transitions.push({ fromClip: ca.id, toClip: cb.id, startFrame: start + 4, frames: FR, name, params: {} });
  for (let s = 0; s < steps; s++) {
    frames.push(start + 4 + Math.round(((s + 0.5) / steps) * FR));
  }
  start += FR + 8;
});
const plan = { version: 1, filmId: 'tsheet', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: start + 10, duration: (start + 10) / 25, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions, titles: [], customShaders: null };
const planPath = path.join(work, 'plan.json');
writeFileSync(planPath, JSON.stringify(plan));
const run = spawnSync(path.join(here, '..', 'bin', 'muninn-renderer.mjs'), ['--plan', planPath, '--frames', frames.join(','), '--frames-dir', work], { stdio: 'inherit' });
if (run.status !== 0) {
  process.exit(run.status ?? 1);
}
const inputs = [];
frames.forEach((f) => inputs.push('-i', path.join(work, `f${String(f).padStart(6, '0')}.png`)));
const layout = frames.map((_, i) => `${(i % steps) * W}_${Math.floor(i / steps) * H}`).join('|');
const m = spawnSync('ffmpeg', ['-v', 'error', '-y', ...inputs, '-filter_complex', `${frames.map((_, i) => `[${i}:v]`).join('')}xstack=inputs=${frames.length}:layout=${layout}[o]`, '-map', '[o]', '-frames:v', '1', out]);
if (m.status !== 0) {
  throw new Error(String(m.stderr));
}
rmSync(work, { recursive: true, force: true });
console.log(`wrote ${out}`);
