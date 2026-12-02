// Calls track.start on the real server for the synthetic video (out/lot6d/moving.mp4: a textured square on a known path) and compares with the truth.
// Usage: node app/scripts/lot6d-track-api.mjs
import { spawn, spawnSync } from 'node:child_process';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const video = path.join(os.homedir(), 'projects/photostory/out/lot6d/moving.mp4');
const child = spawn('dotnet', [path.join(root, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll'), '--cache', path.join(os.homedir(), '.cache/muninn-lot6d-api')], { stdio: ['pipe', 'pipe', 'inherit'] });
let buf = '';
const waiting = new Map();
child.stdout.on('data', (d) => {
  buf += d;
  let i;
  while ((i = buf.indexOf('\n')) >= 0) {
    const line = buf.slice(0, i);
    buf = buf.slice(i + 1);
    try {
      const m = JSON.parse(line);
      if (m.id !== undefined && waiting.has(m.id)) {
        waiting.get(m.id)(m);
      }
    } catch {
      // not a protocol line
    }
  }
});
let n = 1;
const call = (method, params) =>
  new Promise((resolve) => {
    const id = n++;
    waiting.set(id, resolve);
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
  });

const clip = { id: 'c001', kind: 'video', source: video, sourceWidth: 1280, sourceHeight: 720, in: 0, duration: 8, fit: 'contain-blur', hasAudio: true, volume: 1 };
const project = { version: 1, name: 'x', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [{ id: 'f', name: 'x', tracks: { visual: [clip], audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }] };
// The square at t = 0.5 s covers x = 140..290, y = 382..532 (the video is 1280x720).
const t0 = Date.now();
const reply = await call('track.start', { project, clipId: 'c001', at: 0.5, box: { x: 140 / 1280, y: 382 / 720, w: 150 / 1280, h: 150 / 720 } });
if (reply.error) {
  console.log('ERROR', reply.error);
  child.kill();
  process.exit(1);
}
const { track, frames } = reply.result;
console.log('frames', frames, 'keyframes', track.keyframes.length, 'lostAt', track.lostAt, `${Date.now() - t0} ms`);
let worst = 0;
let sum = 0;
for (const k of track.keyframes) {
  const cx = 80 + 120 * k.t + 75;
  const cy = 300 + 110 * Math.sin(1.7 * k.t) + 75;
  const err = Math.hypot(k.x * 1280 - cx, k.y * 720 - cy);
  worst = Math.max(worst, err);
  sum += err;
}
console.log('mean error px (of 1280)', (sum / track.keyframes.length).toFixed(2), 'worst', worst.toFixed(2));
let failed = worst >= 12;

// ---- sound of a video on top: the mix has it only while it is on screen and only when it is not muted ----
const photo = path.join(os.homedir(), 'projects/photostory/out/lot6d/media/Bennett_Lake.jpg');
const filmWith = (overlay) => ({
  version: 1, name: 'x', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: [{ id: 'c001', kind: 'photo', source: photo, sourceWidth: 1000, sourceHeight: 700, duration: 8, fit: 'cover' }], audio: [{ id: 'original', kind: 'original', volume: 1, songs: [] }] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [], overlays: overlay ? [overlay] : [] }],
});
const pip = { id: 'o001', kind: 'video', source: video, sourceWidth: 1280, sourceHeight: 720, in: 0, anchor: 'time', start: 2, duration: 3, hasAudio: true, volume: 1, audioTrack: 'original', x: 0.8, y: 0.7, width: 0.3, animation: { in: 'none', out: 'none', inSeconds: 0.1, outSeconds: 0.1, emphasis: 'none' } };
const measure = (file, from, length) => {
  const r = spawnSync('ffmpeg', ['-v', 'info', '-ss', String(from), '-t', String(length), '-i', file, '-af', 'volumedetect', '-f', 'null', '-'], { encoding: 'utf8' });
  const m = /mean_volume: (-?[\d.]+|-inf) dB/.exec(r.stderr);
  return m ? Number(m[1]) : -Infinity;
};
const dir = path.join(os.homedir(), '.cache/muninn-lot6d-api');
const heard = {};
for (const [name, overlay] of [['with sound', pip], ['muted', { ...pip, volume: 0 }], ['no overlay', null], ['effects track', { ...pip, audioTrack: 'effects' }]]) {
  const out = path.join(dir, `mix-${name.replace(/ /g, '-')}.wav`);
  const reply = await call('audio.export', { project: filmWith(overlay), out, format: 'wav' });
  if (reply.error) {
    heard[name] = `error: ${reply.error.message.split('\n')[0]}`;
    continue;
  }
  heard[name] = { during: measure(out, 2.4, 2.2), outside: measure(out, 5.5, 2) };
}
console.log('mix levels (mean dB)', JSON.stringify(heard));
const loud = (v) => typeof v === 'number' && v > -50;
const ok1 = loud(heard['with sound'].during) && !loud(heard['with sound'].outside);
const ok2 = typeof heard.muted !== 'object' || (!loud(heard.muted.during));
console.log(ok1 ? 'PASS the video on top is heard only while it is on screen' : 'FAIL overlay sound window', ok2 ? 'PASS muted overlay is silent' : 'FAIL muted overlay');
failed = failed || !ok1 || !ok2;
child.kill();
process.exit(failed ? 2 : 0);
