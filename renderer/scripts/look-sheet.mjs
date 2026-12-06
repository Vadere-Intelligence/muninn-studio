#!/usr/bin/env node
// Review helper: draws one photo with a list of looks through the real exporter (same shader as the preview) and writes a contact sheet.
//   node renderer/scripts/look-sheet.mjs <photo> <out.png> [looks.json] [--size 480x270] [--cols 4] [--luts dir]
// looks.json: [{ "label": "...", "look": { ... } }, ...] (default: every preset). A film-wide look can be given as { "film": {...} } in the first entry.
import { spawnSync } from 'node:child_process';
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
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
const size = flag('size', '480x270');
const cols = Number(flag('cols', '4'));
const [W, H] = size.split('x').map(Number);
const [photo, out, looksFile] = args;
if (!photo || !out) {
  console.error('usage: look-sheet.mjs <photo> <out.png> [looks.json] [--size WxH] [--cols N]');
  process.exit(2);
}

let entries;
if (looksFile) {
  entries = JSON.parse(readFileSync(looksFile, 'utf8'));
} else {
  const { build } = await import('esbuild');
  const bundle = path.join(os.tmpdir(), `look-${process.pid}.mjs`);
  await build({ entryPoints: [path.join(here, '..', 'src', 'look.ts')], outfile: bundle, bundle: true, format: 'esm', platform: 'node', logLevel: 'silent' });
  const { PRESETS } = await import(bundle);
  rmSync(bundle, { force: true });
  entries = [{ label: 'Original', look: null }, ...PRESETS.map((p) => ({ label: p.label, look: { preset: p.id } }))];
}

const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work', `looksheet-${process.pid}`);
mkdirSync(work, { recursive: true });
const png = path.join(work, 'photo.png');
const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', photo, '-vf', 'scale=1920:-2', '-frames:v', '1', png]);
if (r.status !== 0) {
  throw new Error(String(r.stderr));
}
const probe = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height', '-of', 'csv=p=0', png]).stdout.toString().trim().split(',').map(Number);
const clips = entries.map((e, i) => ({
  id: `c${i}`, kind: 'photo', asset: png, assetWidth: probe[0], assetHeight: probe[1], startFrame: i * 10, frames: 10, fit: e.fit ?? 'cover', kenBurns: null, look: e.look ?? null,
}));
const plan = {
  version: 1, filmId: 'sheet', width: W, height: H, fps: { num: 25, den: 1 }, totalFrames: entries.length * 10, duration: entries.length * 0.4,
  fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [], look: entries[0]?.film ?? null, luts: entries.find((e) => e.luts)?.luts ?? null,
};
const planPath = path.join(work, 'plan.json');
writeFileSync(planPath, JSON.stringify(plan));
const frames = entries.map((_, i) => i * 10 + 3);
const run = spawnSync(path.join(here, '..', 'bin', 'muninn-renderer.mjs'), ['--plan', planPath, '--frames', frames.join(','), '--frames-dir', work], { stdio: 'inherit' });
if (run.status !== 0) {
  process.exit(run.status ?? 1);
}
const rows = Math.ceil(entries.length / cols);
const inputs = [];
const filters = [];
entries.forEach((e, i) => {
  inputs.push('-i', path.join(work, `f${String(frames[i]).padStart(6, '0')}.png`));
  filters.push(`[${i}:v]drawtext=text='${e.label.replace(/[':]/g, '')}':x=10:y=h-24:fontsize=16:fontcolor=white:box=1:boxcolor=black@0.5:boxborderw=4[v${i}]`);
});
const layout = entries.map((_, i) => `${(i % cols) * W}_${Math.floor(i / cols) * H}`).join('|');
const graph = `${filters.join(';')};${entries.map((_, i) => `[v${i}]`).join('')}xstack=inputs=${entries.length}:layout=${layout}[o]`;
const m = spawnSync('ffmpeg', ['-v', 'error', '-y', ...inputs, '-filter_complex', graph, '-map', '[o]', '-frames:v', '1', out]);
if (m.status !== 0) {
  throw new Error(String(m.stderr));
}
rmSync(work, { recursive: true, force: true });
console.log(`wrote ${out} (${cols}x${rows})`);
