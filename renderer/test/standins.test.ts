import { describe, expect, it } from 'vitest';
import { FrameRenderer, type MediaProvider } from '../src/renderer.js';
import type { FrameState, PlanClip, RenderPlan } from '../src/plan.js';

interface Texture {
  target: string;
  size: number[];
  format: string;
  mipmaps: boolean;
  filters: Record<string, string>;
}

/** Photo, blurred backdrop, colour table, curve, brushes and subject: the units of the layer shader. */
const SAMPLERS = ['0:TEXTURE_2D', '1:TEXTURE_2D', '2:TEXTURE_3D', '3:TEXTURE_2D', '4:TEXTURE_2D_ARRAY', '5:TEXTURE_2D'];

/** A graphics card that only remembers what each texture is made of, and which ones are connected when the layer shader draws. */
function recordingCard() {
  const bound = new Map<string, Texture>();
  let unit = 0;
  let program: { source: string } | null = null;
  const draws: Record<number, Texture>[] = [];
  const at = (target: string): Texture => {
    const tex = bound.get(`${unit}:${target}`)!;
    tex.target = target;
    return tex;
  };
  const known: Record<string, unknown> = {
    TEXTURE0: 0,
    canvas: { addEventListener: () => undefined },
    isContextLost: () => false,
    getExtension: () => ({}),
    getProgramParameter: () => true,
    checkFramebufferStatus: () => 'FRAMEBUFFER_COMPLETE',
    createShader: () => ({ source: '' }),
    shaderSource: (shader: { source: string }, source: string) => void (shader.source = source),
    createProgram: () => ({ source: '' }),
    attachShader: (p: { source: string }, shader: { source: string }) => void (p.source += shader.source),
    useProgram: (p: { source: string }) => void (program = p),
    createTexture: () => ({ target: '', size: [], format: '', mipmaps: false, filters: {} }),
    activeTexture: (u: number) => void (unit = u),
    bindTexture: (target: string, tex: Texture) => void bound.set(`${unit}:${target}`, tex),
    texImage2D: (target: string, _level: number, format: string, w: number, h: number) => void Object.assign(at(target), { size: [w, h], format }),
    texImage3D: (target: string, _level: number, format: string, w: number, h: number, d: number) => void Object.assign(at(target), { size: [w, h, d], format }),
    texParameteri: (target: string, name: string, value: string) => void (at(target).filters[name] = value),
    generateMipmap: (target: string) => void (at(target).mipmaps = true),
    drawArrays: () => {
      if (program?.source.includes('uniform sampler2D uBgTex')) {
        draws.push(Object.fromEntries([...bound].filter(([key]) => SAMPLERS.includes(key)).map(([key, tex]) => [key, { ...tex, filters: { ...tex.filters } }])));
      }
    },
  };
  const gl = new Proxy(known, {
    get: (target, key) => (typeof key !== 'string' || key in target ? target[key as string] : /^[A-Z0-9_]+$/.test(key) ? key : () => (/^create|^get/.test(key) ? {} : undefined)),
  }) as unknown as WebGL2RenderingContext;
  return { gl, draws };
}

const photo = (id: string, fit: PlanClip['fit']): PlanClip => ({ id, kind: 'photo', asset: `/${id}.jpg`, assetWidth: 960, assetHeight: 640, startFrame: 0, frames: 100, fit, kenBurns: null });
const frame = (clip: PlanClip): FrameState => ({ frame: 0, layers: [{ clip, localFrame: 0 }], transition: null, progress: 0, fade: 1, title: null, texts: [] });
/** What a driver that draws with the processor compiles the shader for (Mesa's llvmpipe): any change here is ten more seconds. */
const kind = (textures: Record<string, Texture>): unknown =>
  Object.fromEntries(Object.entries(textures).map(([where, t]) => [where, { format: t.format, mipmaps: t.mipmaps, filters: t.filters, power: t.size.slice(0, 2).map((n) => Number.isInteger(Math.log2(n))) }]));

describe('what the layer shader is given where a scene lacks something', () => {
  it('is made like the real thing, so the shader is compiled once', async () => {
    const { gl, draws } = recordingCard();
    const blurred = photo('a', 'contain-blur');
    const cover = photo('b', 'cover');
    const plan: RenderPlan = { version: 1, filmId: 'x', width: 960, height: 540, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips: [blurred, cover], transitions: [], titles: [] };
    const renderer = new FrameRenderer(gl, plan);
    const media = { loadImage: async () => ({ width: 960, height: 640, close: () => undefined }), getVideoFrame: () => Promise.reject(new Error('no video')), release: () => undefined } as unknown as MediaProvider;
    await renderer.renderFrame(frame(blurred), media);
    await renderer.renderFrame(frame(blurred), media);
    await renderer.renderFrame(frame(cover), media);
    const raster = { width: 24, height: 24, data: Buffer.from(new Uint8Array(576).fill(200)).toString('base64') };
    renderer.setLookOverrides({ clips: { b: { exposure: 0.4, masks: [{ id: 'm', kind: 'brush', strokes: [{ points: [[0.2, 0.2], [0.7, 0.7]], size: 0.2 }], adjust: { exposure: 0.5 } }], backgroundBlur: { amount: 0.5, raster } } as never } });
    await renderer.renderFrame(frame(cover), media);
    expect(draws).toHaveLength(4);
    // the photo itself stays connected, also in the first frame, which makes the stand-ins
    expect(draws.map((d) => (d as unknown as Record<string, Texture>)['0:TEXTURE_2D']!.size)).toEqual([[960, 640], [960, 640], [960, 640], [960, 640]]);
    for (const later of draws.slice(1)) {
      expect(kind(later as never)).toEqual(kind(draws[0] as never));
    }
  });
});
