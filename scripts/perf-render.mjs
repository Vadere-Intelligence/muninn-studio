#!/usr/bin/env node
// Measures the export of the first N frames of a long film: frames per second and the memory of the exporter (Electron) and encoder (ffmpeg) over time.
//   node scripts/perf-render.mjs <plan.json> <frames> <out.mp4> [--hw nvenc|vaapi] [--crf 18] [--all-clips]
// The plan comes from `muninn render project.json --preview-frames 1` (work/<film>/<film>.plan.json, assets already normalised).
import { spawn, execSync } from 'node:child_process';
import { readFileSync, writeFileSync, statSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = resolve(fileURLToPath(import.meta.url), '..', '..');
const args = process.argv.slice(2);
const flag = (name, fallback) => (args.includes(name) ? args[args.indexOf(name) + 1] : fallback);
const [planPath, framesText, out] = args.filter((a, i) => !a.startsWith('--') && !(i > 0 && args[i - 1].startsWith('--')));
const frames = Number(framesText);
const plan = JSON.parse(readFileSync(planPath, 'utf8'));
plan.totalFrames = Math.min(frames, plan.totalFrames);
if (!args.includes('--all-clips')) {
  // --all-clips keeps every clip of the long film in the plan (only the first frames are rendered): shows what a huge plan costs per frame
  plan.clips = plan.clips.filter((c) => c.startFrame < plan.totalFrames);
  plan.transitions = plan.transitions.filter((t) => t.startFrame < plan.totalFrames);
}
plan.duration = plan.totalFrames / (plan.fps.num / plan.fps.den);
plan.fadeOutFrames = 0;
const cut = join(dirname(out), 'perf-plan.json');
writeFileSync(cut, JSON.stringify(plan));
console.log(`${plan.clips.length} clips, ${plan.totalFrames} frames (${plan.duration.toFixed(0)} s) at ${plan.width}x${plan.height}`);

const rendererArgs = [join(here, 'renderer/bin/muninn-renderer.mjs'), '--plan', cut, '--out', out];
if (flag('--hw', null)) {
  rendererArgs.push('--hw', flag('--hw'));
}
if (flag('--crf', null)) {
  rendererArgs.push('--crf', flag('--crf'));
}
const started = Date.now();
const child = spawn('node', rendererArgs, { stdio: ['ignore', 'pipe', 'pipe'] });
let lastLine = '';
const onData = (d) => {
  for (const line of d.toString().split('\n')) {
    if (line.trim()) {
      lastLine = line;
    }
  }
};
child.stdout.on('data', onData);
child.stderr.on('data', onData);

// resident memory of every process in the tree (the exporter is Electron with several processes, plus ffmpeg) every 10 s
const rows = [];
const tree = () => {
  try {
    return execSync(`ps -eo pid,ppid,rss,comm --no-headers`).toString().split('\n').filter(Boolean).map((l) => l.trim().split(/\s+/)).map(([pid, ppid, rss, comm]) => ({ pid: +pid, ppid: +ppid, rss: +rss, comm }));
  } catch {
    return [];
  }
};
const sampler = setInterval(() => {
  const all = tree();
  const mine = new Set([child.pid]);
  let grew = true;
  while (grew) {
    grew = false;
    for (const p of all) {
      if (mine.has(p.ppid) && !mine.has(p.pid)) {
        mine.add(p.pid);
        grew = true;
      }
    }
  }
  const members = all.filter((p) => mine.has(p.pid));
  const electron = members.filter((p) => /electron|muninn/.test(p.comm)).reduce((a, p) => a + p.rss, 0);
  const ffmpeg = members.filter((p) => p.comm === 'ffmpeg').reduce((a, p) => a + p.rss, 0);
  rows.push({ t: Math.round((Date.now() - started) / 1000), electronMb: Math.round(electron / 1024), ffmpegMb: Math.round(ffmpeg / 1024), line: lastLine.slice(-90) });
  console.log(JSON.stringify(rows[rows.length - 1]));
}, 10000);

await new Promise((resolveExit) => child.on('exit', resolveExit));
clearInterval(sampler);
const seconds = (Date.now() - started) / 1000;
const size = statSync(out).size;
console.log(`done: ${plan.totalFrames} frames in ${seconds.toFixed(1)} s = ${(plan.totalFrames / seconds).toFixed(1)} fps, ${(size / 1e6).toFixed(0)} MB`);
console.log(`electron memory: first ${rows[0]?.electronMb} MB, max ${Math.max(...rows.map((r) => r.electronMb))} MB, last ${rows.at(-1)?.electronMb} MB`);
