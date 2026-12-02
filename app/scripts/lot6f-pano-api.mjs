// Lot 6f: panorama detection and joining through the real server, printing what happens to the scenes. Usage: node app/scripts/lot6f-pano-api.mjs
import { spawn } from 'node:child_process';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const media = path.join(os.homedir(), 'projects/photostory-media/photos');
const lot = path.join(os.homedir(), 'projects/photostory/out/lot6f');
const child = spawn('dotnet', [path.join(root, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll'), '--cache', path.join(os.homedir(), '.cache/muninn-lot6f-pano-api')], { stdio: ['pipe', 'pipe', 'inherit'] });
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
const call = (method, params) => new Promise((resolve) => {
  const id = n++;
  waiting.set(id, resolve);
  child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
});
const show = (label, project) => console.log(label, project.films[0].tracks.visual.map((c) => path.basename(c.source) + (c.panorama ? `[${c.panorama}]` : '')).join(' | '), '\nexcluded:', JSON.stringify(project.films[0].excluded.map((e) => [path.basename(e.source), e.reasons[0]])));

const photo = (id, f, w, h) => ({ id, kind: 'photo', source: path.join(media, f), sourceWidth: w, sourceHeight: h, duration: 3, fit: 'cover', transition: { name: 'fade', duration: 0.5 } });
const project = { version: 1, name: 'x', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [{ id: 'f', name: 'x', tracks: { visual: [photo('c001', 'Pizza_12.jpg', 3000, 2000), photo('c002', 'Sunset_at_Bang_Tao_beach_-_01.jpg', 3000, 2000)], audio: [{ id: 'music', kind: 'music', songs: [{ file: path.join(os.homedir(), 'projects/photostory-media/music/kevin-macleod-carefree.mp3'), in: 0, duration: 60 }] }] }, chapters: [], timing: { photoSeconds: 3, snapToBeat: false, transitionSeconds: 0.5 }, excluded: [] }] };
const added = await call('project.addMedia', { project, sources: ['lake_1.jpg', 'lake_2.jpg', 'lake_3.jpg', 'lake_4.jpg'].map((f) => path.join(lot, 'pano', f)), useAi: false });
if (added.error) {
  console.log('addMedia error', added.error);
  process.exit(1);
}
show('after addMedia:', added.result.project);
const detect = await call('pano.detect', { project: added.result.project });
console.log('detect', JSON.stringify(detect.result));
const ids = detect.result.groups[0]?.clipIds ?? [];
const stitched = await call('pano.stitch', { project: added.result.project, clipIds: ids });
if (stitched.error) {
  console.log('stitch error', stitched.error);
  process.exit(1);
}
show('after stitch:', stitched.result.project);
child.kill();
