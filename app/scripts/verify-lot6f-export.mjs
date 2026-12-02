// Lot 6f: real exports of the new output kinds, checked with ffprobe: HDR10 (software x265 and NVENC), 8K HEVC, a vertical canvas by name, and the refusals.
// Usage: node app/scripts/verify-lot6f-export.mjs [--only hdr,8k,canvas] [--out ~/projects/photostory/out/lot6f/export]
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readdirSync, statSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const out = path.resolve(opt('out', path.join(os.homedir(), 'projects/photostory/out/lot6f/export')));
const only = (opt('only', '') ?? '').split(',').filter(Boolean);
const want = (n) => only.length === 0 || only.includes(n);
mkdirSync(out, { recursive: true });
const media = path.join(os.homedir(), 'projects/photostory-media');
const photos = ['Sunset_at_Bang_Tao_beach_-_01.jpg', 'Mountains_in_snow_Mountain_lake_Chola_Valley_Nepal_Himalayas.jpg', 'Pizza_12.jpg'].map((f) => path.join(media, 'photos', f));
const hdrVideo = path.join(media, 'videos/abriss-bahnhofstrasse-hdr-pq-12s.webm');

const child = spawn('dotnet', [path.join(root, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll'), '--cache', path.join(os.homedir(), '.cache/muninn-lot6f-export')], { stdio: ['pipe', 'pipe', 'inherit'] });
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
      } else if (m.method === 'log' && /8K|memoria|procesador|HDR|reframing/i.test(m.params?.line ?? '')) {
        console.log('  log:', m.params.line);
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

const clips = [
  { id: 'c001', kind: 'photo', source: photos[0], sourceWidth: 3000, sourceHeight: 2000, duration: 2.4, fit: 'cover', transition: { name: 'fade', duration: 0.4 }, kenBurns: { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, easing: 'ease-in-out' } },
  { id: 'c002', kind: 'photo', source: photos[1], sourceWidth: 4032, sourceHeight: 2688, duration: 2.4, fit: 'cover', transition: { name: 'fade', duration: 0.4 } },
  { id: 'c003', kind: 'photo', source: photos[2], sourceWidth: 3000, sourceHeight: 2000, duration: 2.0, fit: 'cover' },
];
const project = { version: 1, name: 'Prueba', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [{ id: 'f', name: 'Prueba', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }] };
const hdrClips = [...clips.slice(0, 1).map((c) => ({ ...c, transition: { name: 'fade', duration: 0.4 } })), { id: 'c004', kind: 'video', source: hdrVideo, sourceWidth: 3840, sourceHeight: 2160, in: 1, duration: 3, fit: 'cover', hdr: true, hasAudio: false, volume: 1 }, clips[2]];
const hdrProject = { ...project, films: [{ ...project.films[0], tracks: { visual: hdrClips, audio: [] } }] };

const probe = (file) => {
  const r = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=codec_name,profile,pix_fmt,width,height,color_space,color_transfer,color_primaries,color_range,codec_tag_string,nb_frames:stream_side_data', '-show_frames', '-read_intervals', '%+#1', '-print_format', 'json', file], { encoding: 'utf8' });
  const j = JSON.parse(r.stdout || '{}');
  return { stream: j.streams?.[0] ?? {}, frame: j.frames?.[0] ?? {} };
};
let failed = 0;
const check = (label, ok, detail = '') => {
  console.log(`${ok ? 'PASS' : 'FAIL'} ${label}${detail ? ` (${detail})` : ''}`);
  if (!ok) {
    failed++;
  }
};
const render = async (label, file, params) => {
  const t0 = Date.now();
  const reply = await call('render.start', { out: file, crf: 24, ...params });
  console.log(`${label}: ${reply.error ? `ERROR ${reply.error.message}` : `ok in ${((Date.now() - t0) / 1000).toFixed(1)} s, ${(statSync(file).size / 1e6).toFixed(1)} MB`}`);
  return reply;
};

if (want('limits')) {
  const bad = await call('render.limits', { project, resolution: '8k', codec: 'h264' });
  check('8K with H.264 is refused', bad.result?.ok === false, bad.result?.problems?.[0]);
  const good = await call('render.limits', { project, resolution: '8k', codec: 'hevc', hw: 'auto' });
  console.log('8K limits:', JSON.stringify(good.result));
  check('8K with HEVC passes the memory and encoder check', good.result?.ok === true, JSON.stringify(good.result?.memory));
  const refused = await render('8K H.264', path.join(out, 'refused.mp4'), { project, resolution: '8k', codec: 'h264' });
  check('render.start refuses 8K H.264', Boolean(refused.error));
}

if (want('hdr')) {
  const sw = path.join(out, 'hdr10-software.mp4');
  const r1 = await render('HDR10 x265', sw, { project: hdrProject, resolution: '1080p', codec: 'hevc', hdr: true });
  if (!r1.error) {
    const p = probe(sw);
    check('HDR10 x265: HEVC Main 10', p.stream.codec_name === 'hevc' && /Main 10/.test(p.stream.profile ?? ''), `${p.stream.profile} ${p.stream.pix_fmt}`);
    check('HDR10 x265: PQ + BT.2020', p.stream.color_transfer === 'smpte2084' && p.stream.color_primaries === 'bt2020' && p.stream.color_space === 'bt2020nc', `${p.stream.color_transfer}/${p.stream.color_primaries}/${p.stream.color_space}`);
    check('HDR10 x265: hvc1 tag, 10-bit', p.stream.codec_tag_string === 'hvc1' && p.stream.pix_fmt === 'yuv420p10le');
    const side = JSON.stringify(p.frame.side_data_list ?? []);
    check('HDR10 x265: mastering display and light level in the stream', /Mastering display metadata/.test(side) && /Content light level/.test(side), side.slice(0, 160));
  }
  const nv = path.join(out, 'hdr10-nvenc.mp4');
  const r2 = await render('HDR10 NVENC', nv, { project: hdrProject, resolution: '1080p', codec: 'hevc', hdr: true, hw: 'nvenc' });
  if (!r2.error) {
    const p = probe(nv);
    check('HDR10 NVENC: HEVC Main 10, PQ + BT.2020', /Main 10/.test(p.stream.profile ?? '') && p.stream.color_transfer === 'smpte2084' && p.stream.color_primaries === 'bt2020', `${p.stream.profile} ${p.stream.color_transfer}`);
  }
  const sdr = await render('HDR with H.264', path.join(out, 'refused-hdr.mp4'), { project, resolution: '1080p', codec: 'h264', hdr: true });
  check('HDR10 with H.264 is refused', Boolean(sdr.error));
}

if (want('8k')) {
  const file = path.join(out, 'eight-k.mp4');
  const r = await render('8K HEVC NVENC', file, { project, resolution: '8k', codec: 'hevc', hw: 'nvenc' });
  if (!r.error) {
    const p = probe(file);
    check('8K: 7680x4320 HEVC', p.stream.width === 7680 && p.stream.height === 4320 && p.stream.codec_name === 'hevc', `${p.stream.width}x${p.stream.height}`);
    const frame = path.join(out, 'eight-k-frame.png');
    spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', '1', '-i', file, '-frames:v', '1', '-vf', 'scale=1920:-2', frame]);
    check('8K: a frame decodes', existsSync(frame));
  } else {
    check('8K export', false, r.error.message);
  }
}

if (want('canvas')) {
  const sq = await call('canvas.set', { project, aspect: '1:1' });
  check('canvas 1:1', sq.result?.project?.output?.width === 1080 && sq.result?.project?.output?.height === 1080);
  const file = path.join(out, 'square-1080p.mp4');
  const r = await render('square at 1080p (named size follows the canvas)', file, { project: sq.result.project, resolution: '1080p', codec: 'h264' });
  if (!r.error) {
    const p = probe(file);
    check('square export is 1080x1080', p.stream.width === 1080 && p.stream.height === 1080, `${p.stream.width}x${p.stream.height}`);
  }
  const v = await call('canvas.set', { project: sq.result.project, aspect: '9:16' });
  const vf = path.join(out, 'vertical-720p.mp4');
  const r2 = await render('vertical at 720p', vf, { project: v.result.project, resolution: '720p', codec: 'h264' });
  if (!r2.error) {
    const p = probe(vf);
    check('vertical 720p export is 720x1280', p.stream.width === 720 && p.stream.height === 1280, `${p.stream.width}x${p.stream.height}`);
  }
}

child.kill();
console.log(failed === 0 ? 'ALL PASS' : `${failed} FAILED`);
process.exit(failed === 0 ? 0 : 1);
void readdirSync;
