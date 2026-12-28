// Runs inside the hidden Electron window (nodeIntegration on). Reads the plan, renders every frame with
// WebGL2 and pipes raw RGBA to an ffmpeg encoder (or dumps a few PNG frames for review).
import { spawn, spawnSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { ipcRenderer } from 'electron';
import { describeFrame, type PlanClip, type RenderPlan } from '../plan.js';
import { FrameRenderer, type MediaProvider } from '../renderer.js';
import { RawVideoStream } from './ffmpegVideo.js';
import { encoderArgs } from './encoder.js';
import { resolveTool } from './toolPath.js';
import type { CustomShader } from '../customShaders.js';
import { shaderCompileError } from '../shaderCheck.js';
import { listTransitions } from '../transitionLibrary.js';
import { setTileProvider } from '../map/tiles.js';
import { fetchTileBytes } from '../map/tileFetch.js';
import { setRendererLocale } from '../locale.js';

function log(line: string): void {
  ipcRenderer.send('log', line);
}

/** The message of an ffmpeg that could not be started: where it was looked for and why it failed. */
function encoderStartFailed(e: Error): string {
  return `ffmpeg could not be started (${resolveTool('ffmpeg')}): ${e.message}. Muninn needs ffmpeg to export: reinstall Muninn, or set MUNINN_FFMPEG to the ffmpeg program.`;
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
      p = readFile(clip.asset).then((bytes) => createImageBitmap(new Blob([bytes]), { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' }));
      this.images.set(clip.id, p);
    }
    return p;
  }

  // The mask of a luma / displacement transition; a missing or damaged file rejects and the renderer draws a fade instead.
  loadMask(file: string): Promise<ImageBitmap> {
    return readFile(file).then((bytes) => createImageBitmap(new Blob([bytes]), { imageOrientation: 'flipY', premultiplyAlpha: 'none', colorSpaceConversion: 'none' }));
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
        // a failure shows up when the frame needs the photo
        void this.loadImage(c).catch(() => undefined);
      }
    }
  }

  release(clip: PlanClip): void {
    this.streams.get(clip.id)?.stop();
    this.streams.delete(clip.id);
    const img = this.images.get(clip.id);
    if (img) {
      void img.then((b) => b.close()).catch(() => undefined);
      this.images.delete(clip.id);
    }
  }
}

/** Set when the GPU drops the context: from then on read-backs return black, so the export must stop instead of writing them. */
let contextLost = false;

/** Throws when the drawing context is gone (driver reset, GPU hang): better a failed export than a film that turns black. */
function checkContext(gl: WebGL2RenderingContext, frame: number): void {
  if (contextLost || gl.isContextLost()) {
    throw new Error(`The graphics card lost the drawing context at frame ${frame}; the export was stopped so it does not turn black.`);
  }
}

function createContext(plan: RenderPlan): WebGL2RenderingContext {
  const canvas = document.getElementById('gl') as HTMLCanvasElement;
  canvas.addEventListener('webglcontextlost', (e) => {
    e.preventDefault();
    contextLost = true;
    log('ERROR WebGL context lost');
  });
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
    checkContext(gl, f);
    const out = path.join(dir, `f${String(f).padStart(6, '0')}.png`);
    const r = spawnSync(
      resolveTool('ffmpeg'),
      ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', `${plan.width}x${plan.height}`, '-i', '-', '-vf', 'vflip', '-frames:v', '1', out],
      { input: Buffer.from(pixels.buffer, pixels.byteOffset, pixels.byteLength), maxBuffer: 1 << 26, windowsHide: true },
    );
    if (r.error) {
      throw new Error(encoderStartFailed(r.error));
    }
    if (r.status !== 0) {
      throw new Error(`ffmpeg PNG dump failed: ${String(r.stderr)}`);
    }
    log(`frame ${f} -> ${out}`);
    log(`TEXTURES ${f} ${JSON.stringify(renderer.cacheSizes())}`);
  }
}

async function exportVideo(plan: RenderPlan, out: string, hw: string | undefined, crf: number, codec: string, hdr: boolean): Promise<void> {
  const gl = createContext(plan);
  const renderer = new FrameRenderer(gl, plan);
  const media = new ExportMedia(plan);
  const W = plan.width;
  const H = plan.height;
  const frameBytes = W * H * 4;

  const enc = spawn(resolveTool('ffmpeg'), encoderArgs(plan, out, hw, crf, codec, hdr), { stdio: ['pipe', 'inherit', 'pipe'], windowsHide: true });
  let encErr = '';
  enc.stderr.on('data', (d: Buffer) => {
    encErr += d.toString();
  });
  let encExit: number | null = null;
  /** Set when the encoder could not be started at all (missing ffmpeg, no permission): it never exits, so this ends the export instead. */
  let encSpawnError: Error | null = null;
  const encDone = new Promise<number>((resolve) => {
    enc.on('error', (e) => {
      encSpawnError ??= e;
      encExit ??= -1;
      resolve(encExit);
    });
    enc.on('close', (code) => {
      encExit ??= code ?? 1;
      resolve(encExit);
    });
  });
  const encoderFailed = (): Error =>
    encSpawnError ? new Error(encoderStartFailed(encSpawnError)) : new Error(`ffmpeg encoder exited (${String(encExit)}): ${encErr.trim().split('\n').slice(-5).join(' | ')}`);
  enc.stdin.on('error', () => {
    // reported through the exit code (or the spawn error)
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
  const writeFrame = async (pboIndex: number, frame: number): Promise<void> => {
    const buf = pool.pop() ?? Buffer.allocUnsafe(frameBytes);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, pbos[pboIndex] as WebGLBuffer);
    gl.getBufferSubData(gl.PIXEL_PACK_BUFFER, 0, buf);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    // A lost context reads back zeros without any error: never hand those to the encoder.
    checkContext(gl, frame);
    if (encExit !== null || enc.stdin.destroyed) {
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
  try {
    for (let f = 0; f < total; f++) {
      await renderer.renderFrame(describeFrame(plan, f), media);
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, renderer.output.fbo);
      gl.bindBuffer(gl.PIXEL_PACK_BUFFER, pbos[f % RING] as WebGLBuffer);
      gl.readPixels(0, 0, W, H, gl.RGBA, gl.UNSIGNED_BYTE, 0);
      gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
      // Hand the frame's commands to the GPU now: Chromium would otherwise keep them buffered until the read-back of this frame, two frames later, which then
      // waits for the whole frame to be drawn instead of finding it ready.
      gl.flush();
      if (f >= RING - 1) {
        await writeFrame((f - (RING - 1)) % RING, f - (RING - 1));
      }
      const now = performance.now();
      if (now - lastLog > 3000) {
        lastLog = now;
        log(`frame ${f + 1}/${total}  ${((f + 1) / ((now - t0) / 1000)).toFixed(1)} fps`);
      }
    }
    for (let f = Math.max(0, total - (RING - 1)); f < total; f++) {
      await writeFrame(f % RING, f);
    }
  } catch (e) {
    // Stop the encoder at once: closing its input would let it finish a film that ends early.
    enc.kill('SIGKILL');
    throw e;
  }
  // who started this counts how long it goes without a frame: from here on it is the encoder that has to finish
  log('FRAMES_DRAWN');
  enc.stdin.end();
  const code = await encDone;
  if (encSpawnError) {
    throw encoderFailed();
  }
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
    checkContext(gl, 14);
    const out = path.join(dir, `${name}.png`);
    const r = spawnSync(resolveTool('ffmpeg'), ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', '480x270', '-i', '-', '-vf', 'vflip', '-frames:v', '1', out], {
      input: Buffer.from(pixels.buffer, pixels.byteOffset, pixels.byteLength),
      windowsHide: true,
    });
    if (r.error) {
      throw new Error(encoderStartFailed(r.error));
    }
    if (r.status !== 0) {
      throw new Error(String(r.stderr));
    }
  }
}

/** Compiles an imported transition or effect as the film would, and says what is wrong with it (null = nothing). Without a graphics context there is no answer. */
function checkShader(file: string): void {
  if (!document.createElement('canvas').getContext('webgl2')) {
    throw new Error('WebGL2 is not available in this Electron instance');
  }
  log(`SHADER_PROBLEM ${JSON.stringify(shaderCompileError(JSON.parse(readFileSync(file, 'utf8')) as CustomShader))}`);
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
  const shader = arg('check-shader');
  if (shader) {
    checkShader(shader);
    return;
  }
  const planPath = arg('plan');
  if (!planPath) {
    throw new Error('Usage: muninn-renderer --plan plan.json (--out video.mp4 [--hw vaapi|nvenc|videotoolbox] [--crf 18] [--codec h264|hevc] [--hdr 1] | --frames 10,200 --frames-dir dir)');
  }
  const plan = JSON.parse(readFileSync(planPath, 'utf8')) as RenderPlan;
  if (plan.version !== 1) {
    throw new Error(`Unsupported plan version ${plan.version}`);
  }
  // The map labels the film burns in follow its language (the preview follows the app's, which is the same one).
  if (plan.locale === 'en' || plan.locale === 'es') {
    setRendererLocale(plan.locale);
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
