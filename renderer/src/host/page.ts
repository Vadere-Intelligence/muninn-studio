// Runs inside the hidden Electron window (nodeIntegration on). Reads the plan, renders every frame with
// WebGL2 and pipes raw RGBA to an ffmpeg encoder (or dumps a few PNG frames for review).
import { spawn, spawnSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { ipcRenderer } from 'electron';
import { describeFrame, type PlanClip, type RenderPlan } from '../plan.js';
import { FrameRenderer, type MediaProvider } from '../renderer.js';
import { RawVideoStream } from './ffmpegVideo.js';
import { encoderArgs } from './encoder.js';
import { listTransitions } from '../transitionLibrary.js';
import { setTileProvider } from '../map/tiles.js';
import { fetchTileBytes } from '../map/tileFetch.js';

function log(line: string): void {
  ipcRenderer.send('log', line);
}

function arg(name: string): string | undefined {
  const prefix = `--${name}=`;
  const found = process.argv.find((a) => a.startsWith(prefix));
  return found === undefined ? undefined : found.slice(prefix.length);
}

class ExportMedia implements MediaProvider {
  private readonly streams = new Map<string, RawVideoStream>();
  private readonly images = new Map<string, Promise<ImageBitmap>>();

  constructor(private readonly plan: RenderPlan) {}

  // flipY is baked in here: UNPACK_FLIP_Y_WEBGL is ignored for ImageBitmap sources.
  loadImage(clip: PlanClip): Promise<ImageBitmap> {
    let p = this.images.get(clip.id);
    if (!p) {
      const bytes = readFileSync(clip.asset);
      p = createImageBitmap(new Blob([bytes]), { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
      this.images.set(clip.id, p);
    }
    return p;
  }

  async getVideoFrame(clip: PlanClip, localFrame: number) {
    let stream = this.streams.get(clip.id);
    if (!stream) {
      stream = new RawVideoStream(clip.asset, clip.assetWidth, clip.assetHeight, this.plan.fps);
      this.streams.set(clip.id, stream);
    }
    const data = await stream.frame(localFrame);
    return { data: new Uint8Array(data.buffer, data.byteOffset, data.byteLength), width: clip.assetWidth, height: clip.assetHeight };
  }

  prefetch(clips: PlanClip[]): void {
    for (const c of clips) {
      if (c.kind === 'photo') {
        void this.loadImage(c);
      }
    }
  }

  release(clip: PlanClip): void {
    this.streams.get(clip.id)?.stop();
    this.streams.delete(clip.id);
    const img = this.images.get(clip.id);
    if (img) {
      void img.then((b) => b.close());
      this.images.delete(clip.id);
    }
  }
}

function createContext(plan: RenderPlan): WebGL2RenderingContext {
  const canvas = document.getElementById('gl') as HTMLCanvasElement;
  canvas.width = 16;
  canvas.height = 16;
  const gl = canvas.getContext('webgl2', {
    alpha: false,
    antialias: false,
    depth: false,
    stencil: false,
    preserveDrawingBuffer: false,
    powerPreference: 'high-performance',
  });
  if (!gl) {
    throw new Error('WebGL2 is not available in this Electron instance');
  }
  const dbg = gl.getExtension('WEBGL_debug_renderer_info');
  const renderer = dbg ? String(gl.getParameter(dbg.UNMASKED_RENDERER_WEBGL)) : 'unknown';
  log(`GL renderer: ${renderer}; max texture ${String(gl.getParameter(gl.MAX_TEXTURE_SIZE))}; output ${plan.width}x${plan.height}`);
  return gl;
}

async function dumpFrames(plan: RenderPlan, frames: number[], dir: string): Promise<void> {
  const gl = createContext(plan);
  const renderer = new FrameRenderer(gl, plan);
  const media = new ExportMedia(plan);
  for (const f of frames) {
    await renderer.renderFrame(describeFrame(plan, f), media);
    const pixels = renderer.readPixelsSync();
    const out = path.join(dir, `f${String(f).padStart(6, '0')}.png`);
    const r = spawnSync(
      'ffmpeg',
      ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', `${plan.width}x${plan.height}`, '-i', '-', '-vf', 'vflip', '-frames:v', '1', out],
      { input: Buffer.from(pixels.buffer, pixels.byteOffset, pixels.byteLength), maxBuffer: 1 << 26 },
    );
    if (r.status !== 0) {
      throw new Error(`ffmpeg PNG dump failed: ${String(r.stderr)}`);
    }
    log(`frame ${f} -> ${out}`);
  }
}

async function exportVideo(plan: RenderPlan, out: string, hw: string | undefined, crf: number, codec: string, hdr: boolean): Promise<void> {
  const gl = createContext(plan);
  const renderer = new FrameRenderer(gl, plan);
  const media = new ExportMedia(plan);
  const W = plan.width;
  const H = plan.height;
  const frameBytes = W * H * 4;

  const enc = spawn('ffmpeg', encoderArgs(plan, out, hw, crf, codec, hdr), { stdio: ['pipe', 'inherit', 'pipe'] });
  let encErr = '';
  enc.stderr.on('data', (d: Buffer) => {
    encErr += d.toString();
  });
  let encExit: number | null = null;
  const encDone = new Promise<number>((resolve) => {
    enc.on('close', (code) => {
      encExit = code ?? 1;
      resolve(encExit);
    });
  });
  const encoderFailed = (): Error => new Error(`ffmpeg encoder exited (${String(encExit)}): ${encErr.trim().split('\n').slice(-5).join(' | ')}`);
  enc.stdin.on('error', () => {
    // reported through the exit code
  });

  // PBO ring for asynchronous read-back.
  const RING = 3;
  const pbos: WebGLBuffer[] = [];
  for (let i = 0; i < RING; i++) {
    const b = gl.createBuffer();
    if (!b) {
      throw new Error('Cannot create a PBO');
    }
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, b);
    gl.bufferData(gl.PIXEL_PACK_BUFFER, frameBytes, gl.STREAM_READ);
    pbos.push(b);
  }
  gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);

  const pool: Buffer[] = [];
  const writeFrame = async (pboIndex: number): Promise<void> => {
    const buf = pool.pop() ?? Buffer.allocUnsafe(frameBytes);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, pbos[pboIndex] as WebGLBuffer);
    gl.getBufferSubData(gl.PIXEL_PACK_BUFFER, 0, buf);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    if (encExit !== null) {
      throw encoderFailed();
    }
    const ok = enc.stdin.write(buf, () => {
      pool.push(buf);
    });
    if (!ok) {
      await Promise.race([new Promise<void>((resolve) => enc.stdin.once('drain', () => resolve())), encDone]);
      if (encExit !== null) {
        throw encoderFailed();
      }
    }
  };

  const total = plan.totalFrames;
  const t0 = performance.now();
  let lastLog = t0;
  for (let f = 0; f < total; f++) {
    await renderer.renderFrame(describeFrame(plan, f), media);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, renderer.output.fbo);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, pbos[f % RING] as WebGLBuffer);
    gl.readPixels(0, 0, W, H, gl.RGBA, gl.UNSIGNED_BYTE, 0);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    if (f >= RING - 1) {
      await writeFrame((f - (RING - 1)) % RING);
    }
    const now = performance.now();
    if (now - lastLog > 3000) {
      lastLog = now;
      log(`frame ${f + 1}/${total}  ${((f + 1) / ((now - t0) / 1000)).toFixed(1)} fps`);
    }
  }
  for (let f = Math.max(0, total - (RING - 1)); f < total; f++) {
    await writeFrame(f % RING);
  }
  enc.stdin.end();
  const code = await encDone;
  if (code !== 0) {
    throw new Error(`ffmpeg encoder failed (${code}): ${encErr.trim().split('\n').slice(-5).join(' | ')}`);
  }
  const seconds = (performance.now() - t0) / 1000;
  log(`RENDER_STATS ${JSON.stringify({ frames: total, seconds: Number(seconds.toFixed(2)), fps: Number((total / seconds).toFixed(2)) })}`);
}

/** Compiles every transition and renders each one at 50 % between two images (contact-sheet material). */
async function checkTransitions(dir: string, a: string, b: string): Promise<void> {
  const clip = (id: string, asset: string, startFrame: number): PlanClip => ({
    id, kind: 'photo', asset, assetWidth: 1600, assetHeight: 900, startFrame, frames: 20, fit: 'cover', kenBurns: null,
  });
  const names = listTransitions().map((t) => t.name);
  const plan: RenderPlan = {
    version: 1, filmId: 'check', width: 480, height: 270, fps: { num: 25, den: 1 }, totalFrames: 30, duration: 1.2,
    fadeInFrames: 0, fadeOutFrames: 0,
    clips: [clip('a', a, 0), clip('b', b, 10)],
    transitions: [{ fromClip: 'a', toClip: 'b', startFrame: 10, frames: 10, name: names[0] as string, params: {} }],
    titles: [],
  };
  const gl = createContext(plan);
  const renderer = new FrameRenderer(gl, plan);
  const failures = renderer.compileAllTransitions(names);
  log(`TRANSITION_FAILURES ${JSON.stringify(failures)}`);
  const media = new ExportMedia(plan);
  for (const name of names) {
    if (failures[name]) {
      continue;
    }
    const t = plan.transitions[0];
    if (!t) {
      continue;
    }
    t.name = name;
    await renderer.renderFrame(describeFrame(plan, 14), media);
    const pixels = renderer.readPixelsSync();
    const out = path.join(dir, `${name}.png`);
    const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', '480x270', '-i', '-', '-vf', 'vflip', '-frames:v', '1', out], {
      input: Buffer.from(pixels.buffer, pixels.byteOffset, pixels.byteLength),
    });
    if (r.status !== 0) {
      throw new Error(String(r.stderr));
    }
  }
}

/** Online map tiles are only asked for by plans whose maps say `online` (the project's opt-in). */
setTileProvider({
  async get(z, x, y) {
    const bytes = await fetchTileBytes(z, x, y);
    return bytes ? createImageBitmap(new Blob([new Uint8Array(bytes)])) : null;
  },
});

async function main(): Promise<void> {
  const checkDir = arg('check-transitions');
  if (checkDir) {
    await checkTransitions(checkDir, arg('a') ?? '', arg('b') ?? '');
    return;
  }
  const planPath = arg('plan');
  if (!planPath) {
    throw new Error('Usage: muninn-renderer --plan plan.json (--out video.mp4 [--hw vaapi|nvenc] [--crf 18] [--codec h264|hevc] [--hdr 1] | --frames 10,200 --frames-dir dir)');
  }
  const plan = JSON.parse(readFileSync(planPath, 'utf8')) as RenderPlan;
  if (plan.version !== 1) {
    throw new Error(`Unsupported plan version ${plan.version}`);
  }
  const framesArg = arg('frames');
  if (framesArg) {
    await dumpFrames(plan, framesArg.split(',').map(Number), arg('frames-dir') ?? '.');
  } else {
    const out = arg('out');
    if (!out) {
      throw new Error('--out is required');
    }
    await exportVideo(plan, out, arg('hw'), Number(arg('crf') ?? '18'), arg('codec') ?? 'h264', arg('hdr') === '1');
  }
}

main().then(
  () => ipcRenderer.send('done', 0),
  (e: unknown) => {
    log(`ERROR ${e instanceof Error ? (e.stack ?? e.message) : String(e)}`);
    ipcRenderer.send('done', 1);
  },
);
void pathToFileURL;
