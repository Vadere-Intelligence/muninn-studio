#!/usr/bin/env node
// Profiles the app server (JSON-RPC over stdio) on a big folder: start-up, project.new, update/retime latency, reply sizes,
// preview.prepare (cold and warm), peak memory of the server process.
//   node scripts/perf-server.mjs <media-folder> <cache-dir> [--server <dir with muninn-server.dll>] [--photo-seconds 4.5] [--out result.json] [--project-out project.json]
import { spawn, execSync } from 'node:child_process';
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { homedir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = resolve(fileURLToPath(import.meta.url), '..', '..');
const args = process.argv.slice(2);
const flag = (name, fallback) => {
  const i = args.indexOf(name);
  return i >= 0 ? args[i + 1] : fallback;
};
const [media, cache] = args.filter((a, i) => !a.startsWith('--') && !(i > 0 && args[i - 1].startsWith('--')));
if (!media || !cache) {
  console.error('usage: perf-server.mjs <media-folder> <cache-dir> [--server DIR] [--photo-seconds N] [--out FILE] [--skip-preview]');
  process.exit(2);
}
const serverDir = flag('--server', join(here, 'src/Muninn.Server/bin/Release/net10.0'));
const photoSeconds = flag('--photo-seconds', null);
const songsDir = join(homedir(), 'projects/photostory-media/music');
const songs = ['kevin-macleod-carefree.mp3', 'kevin-macleod-gymnopedie-no-1.mp3', 'kevin-macleod-local-forecast-elevator.mp3', 'kevin-macleod-pixel-peeker-polka-faster.mp3'].map((f) => join(songsDir, f));

const t0 = performance.now();
const child = spawn('dotnet', [join(serverDir, 'muninn-server.dll'), '--cache', cache], { stdio: ['pipe', 'pipe', 'inherit'], env: { ...process.env, MUNINN_APP_CACHE: cache } });
let nextId = 1;
const waiting = new Map();
let buffer = '';
const notes = { progress: 0, bytes: 0 };
const stageSpans = new Map();
child.stdout.on('data', (d) => {
  buffer += d.toString();
  let nl;
  while ((nl = buffer.indexOf('\n')) >= 0) {
    const line = buffer.slice(0, nl);
    buffer = buffer.slice(nl + 1);
    notes.bytes += Buffer.byteLength(line) + 1;
    const msg = JSON.parse(line);
    if (msg.id !== undefined && waiting.has(msg.id)) {
      const w = waiting.get(msg.id);
      waiting.delete(msg.id);
      w({ msg, bytes: Buffer.byteLength(line) + 1 });
    } else if (msg.method === 'progress') {
      notes.progress++;
      const key = `${msg.params.task}:${msg.params.stage}`;
      const span = stageSpans.get(key) ?? { first: performance.now(), last: 0 };
      span.last = performance.now();
      stageSpans.set(key, span);
    }
  }
});

function call(method, params) {
  const id = nextId++;
  const start = performance.now();
  const line = JSON.stringify({ jsonrpc: '2.0', id, method, params });
  return new Promise((resolveCall, reject) => {
    waiting.set(id, ({ msg, bytes }) => {
      const ms = performance.now() - start;
      if (msg.error) {
        reject(new Error(`${method}: ${msg.error.message}`));
      } else {
        resolveCall({ result: msg.result, ms, replyBytes: bytes, requestBytes: Buffer.byteLength(line) });
      }
    });
    child.stdin.write(line + '\n');
  });
}

const rssMb = () => {
  try {
    return Math.round(Number(execSync(`awk '/VmHWM/ {print $2}' /proc/${child.pid}/status`).toString()) / 1024);
  } catch {
    return -1;
  }
};
// resident memory split into anonymous (heap) and file-backed (mapped files: reclaimable page cache), sampled while the server works
let peakAnon = 0;
let peakFile = 0;
const sampler = setInterval(() => {
  try {
    const status = readFileSync(`/proc/${child.pid}/status`, 'utf8');
    const kb = (name) => Number(new RegExp(`${name}:\\s+(\\d+)`).exec(status)?.[1] ?? 0) / 1024;
    peakAnon = Math.max(peakAnon, kb('RssAnon'));
    peakFile = Math.max(peakFile, kb('RssFile'));
  } catch {
    // process gone
  }
}, 1000);

const report = { media, photoSeconds };
const row = (name, r, extra = {}) => {
  report[name] = { ms: Math.round(r.ms), requestKB: Math.round(r.requestBytes / 1024), replyKB: Math.round(r.replyBytes / 1024), ...extra };
  console.log(name.padEnd(28), `${String(Math.round(r.ms)).padStart(8)} ms   request ${String(Math.round(r.requestBytes / 1024)).padStart(7)} KB   reply ${String(Math.round(r.replyBytes / 1024)).padStart(7)} KB`, Object.keys(extra).length ? JSON.stringify(extra) : '');
};

const info = await call('server.info', {});
report.startupMs = Math.round(performance.now() - t0);
console.log('server start -> server.info', report.startupMs, 'ms (', info.result.methods.length, 'methods )');

const timing = photoSeconds ? { photoSeconds: Number(photoSeconds), snapToBeat: true, transitionSeconds: 'auto' } : undefined;
const created = await call('project.new', { mediaFolder: media, songs, style: 'travel', seed: 7, timing, useAi: true });
let project = created.result.project;
const film = () => project.films[0];
row('project.new', created, { clips: film().tracks.visual.length, excluded: (film().excluded ?? []).length, planClips: created.result.plan.clips.length, seconds: Math.round(created.result.plan.duration ?? 0), rssMb: rssMb() });
report.projectNewStages = Object.fromEntries([...stageSpans].map(([k, v]) => [k, Math.round(v.last - v.first)]));
console.log('project.new stage spans (first to last progress, ms)', JSON.stringify(report.projectNewStages), 'new-to-first-progress is probing');
report.filmClips = film().tracks.visual.length;
report.filmSeconds = created.result.plan.duration;

const projectPath = flag('--project-out', join(cache, `perf-${Date.now()}.project.json`));
row('project.save', await call('project.save', { path: projectPath, project }));
row('project.open', await call('project.open', { path: projectPath }));

const ids = film().tracks.visual.map((c) => c.id);
const updated = await call('project.update', { project, durations: { [ids[Math.floor(ids.length / 2)]]: 7 } });
project = updated.result.project;
row('project.update (1 duration)', updated);
const shuffled = await call('project.update', { project, shuffleTransitions: 3 });
project = shuffled.result.project;
row('project.update (shuffle)', shuffled);
const reordered = film().tracks.visual.map((c) => c.id);
[reordered[3], reordered[reordered.length - 4]] = [reordered[reordered.length - 4], reordered[3]];
film().tracks.visual = reordered.map((id) => film().tracks.visual.find((c) => c.id === id));
const reorderedReply = await call('project.update', { project });
project = reorderedReply.result.project;
row('project.update (reorder)', reorderedReply);
const retimed = await call('project.retime', { project, timing: { photoSeconds: 4, snapToBeat: true, transitionSeconds: 'auto' } });
project = retimed.result.project;
row('project.retime', retimed, { seconds: Math.round(retimed.result.plan.duration ?? 0) });
row('project.excluded', await call('project.excluded', { project }));

if (!args.includes('--skip-preview')) {
  const cold = await call('preview.prepare', { project, width: 960, deferAudio: true });
  row('preview.prepare (cold)', cold, { thumbs: Object.keys(cold.result.thumbnails).length, rssMb: rssMb() });
  if (cold.result.audioPending) {
    const audio = await call('preview.audio', { path: cold.result.audioPending });
    row('preview.audio (cold mix)', audio);
  }
  const warm = await call('preview.prepare', { project, width: 960, deferAudio: true });
  row('preview.prepare (warm)', warm);
}

report.serverPeakRssMb = rssMb();
report.peakAnonMb = Math.round(peakAnon);
report.peakFileMb = Math.round(peakFile);
console.log('peak anonymous', report.peakAnonMb, 'MB, peak file-backed', report.peakFileMb, 'MB');
clearInterval(sampler);
console.log('server peak RSS', report.serverPeakRssMb, 'MB; progress notifications', notes.progress, '; total server->client', Math.round(notes.bytes / 1024), 'KB');
report.progressNotifications = notes.progress;
if (flag('--out', null)) {
  writeFileSync(flag('--out'), JSON.stringify(report, null, 2));
}
child.stdin.end();
setTimeout(() => process.exit(0), 500);
