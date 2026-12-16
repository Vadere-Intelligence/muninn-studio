import { describe, expect, it } from 'vitest';
import { DetailTexture } from '../src/detailTexture.js';
import { FrameRenderer, type MediaProvider } from '../src/renderer.js';
import type { FrameState, PlanClip, RenderPlan } from '../src/plan.js';

interface Texture {
  target: string;
  size: number[];
  format: string;
  mipmaps: boolean;
  filters: Record<string, string>;
}

/** Photo, blurred backdrop, colour table, curve, brushes, subject and the sharp part of the photo: the units of the layer shader. */
const SAMPLERS = ['0:TEXTURE_2D', '1:TEXTURE_2D', '2:TEXTURE_3D', '3:TEXTURE_2D', '4:TEXTURE_2D_ARRAY', '5:TEXTURE_2D', '7:TEXTURE_2D'];

/** A graphics card that only remembers what each texture is made of, and which ones are connected when the layer shader draws. */
function recordingCard() {
  const bound = new Map<string, Texture>();
  let unit = 0;
  let program: { source: string } | null = null;
  const draws: Record<number, Texture>[] = [];
  const freed: Texture[] = [];
  const calls: string[] = [];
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
    texStorage2D: (target: string, levels: number, format: string, w: number, h: number) => void Object.assign(at(target), { size: [w, h], format, mipmaps: levels > 1 }),
    texSubImage2D: () => undefined,
    clear: () => void calls.push('clear'),
    blitFramebuffer: () => void calls.push('copy'),
    deleteTexture: (tex: Texture) => void freed.push(tex),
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
  return { gl, draws, freed, calls };
}

const photo = (id: string, fit: PlanClip['fit']): PlanClip => ({ id, kind: 'photo', asset: `/${id}.jpg`, assetWidth: 960, assetHeight: 640, startFrame: 0, frames: 100, fit, kenBurns: null });
const film = (clips: PlanClip[]): RenderPlan => ({ version: 1, filmId: 'x', width: 960, height: 540, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips, transitions: [], titles: [] });
const pictures = () => ({ loadImage: async (c: PlanClip) => ({ width: c.assetWidth, height: c.assetHeight, close: () => undefined }), getVideoFrame: () => Promise.reject(new Error('no video')), release: () => undefined }) as unknown as MediaProvider;
const frame = (clip: PlanClip): FrameState => ({ frame: 0, layers: [{ clip, localFrame: 0 }], transition: null, progress: 0, fade: 1, title: null, texts: [] });
/** What a driver that draws with the processor compiles the shader for (Mesa's llvmpipe): any change here is ten more seconds. */
const kind = (textures: Record<string, Texture>): unknown =>
  Object.fromEntries(Object.entries(textures).map(([where, t]) => [where, { format: t.format, mipmaps: t.mipmaps, filters: t.filters, power: t.size.slice(0, 2).map((n) => Number.isInteger(Math.log2(n))) }]));

describe('what the layer shader is given where a scene lacks something', () => {
  it('is made like the real thing, so the shader is compiled once', async () => {
    const { gl, draws } = recordingCard();
    const blurred = photo('a', 'contain-blur');
    const cover = photo('b', 'cover');
    const renderer = new FrameRenderer(gl, film([blurred, cover]));
    const media = pictures();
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

  it('also where the sharp part of a photo is still on its way', async () => {
    const { gl, draws } = recordingCard();
    const clip = photo('a', 'cover');
    const renderer = new FrameRenderer(gl, film([clip]));
    const media = pictures();
    const view = { x: 0.4, y: 0.4, w: 0.2, h: 0.2, frameWidth: 4800, frameHeight: 2700, width: 960, height: 540 };
    renderer.setPhotoDetails(new Map([['a', { photoWidth: 4800, photoHeight: 3200, part: null }]]));
    await renderer.renderView(frame(clip), media, view);
    const part = new DetailTexture(gl, 1500, 1100);
    part.finish();
    renderer.setPhotoDetails(new Map([['a', { photoWidth: 4800, photoHeight: 3200, part: { tex: part.tex, width: 1500, height: 1100, region: { x: 0.3, y: 0.3, w: 0.4, h: 0.4 } } }]]));
    await renderer.renderView(frame(clip), media, view);
    const sharp = draws.map((d) => (d as unknown as Record<string, Texture>)['7:TEXTURE_2D']!);
    expect(sharp.map((t) => t.size)).toEqual([[3, 3], [1500, 1100]]);
    expect(kind(draws[0] as never)).toEqual(kind(draws[1] as never));
  });
});

describe('a scene that is over', () => {
  it('gives back the sharp parts of both photos of a pair', async () => {
    const { gl, freed } = recordingCard();
    const detail = (asset: string) => ({ asset, width: 1500, height: 1100, region: { x: 0.2, y: 0.2, w: 0.5, h: 0.5 }, photoWidth: 3000, photoHeight: 2200 });
    const pair = { ...photo('b', 'cover'), leftWidth: 470, rightWidth: 470, gutter: 20, detail: detail('/b-part.png') };
    const two = { ...photo('a', 'cover'), frames: 50, detail: detail('/a-part.png'), pair } as unknown as PlanClip;
    const after = { ...photo('c', 'cover'), startFrame: 50 };
    for (const end of ['release', 'retainOnly'] as const) {
      freed.length = 0;
      const renderer = new FrameRenderer(gl, film([two, after]));
      const released: string[] = [];
      const kept: string[][] = [];
      const media = { ...pictures(), release: (c: PlanClip) => void released.push(c.id), retainOnly: (ids: Set<string>) => void kept.push([...ids]) };
      await renderer.renderFrame(frame(two), media);
      const loaded = ['a', 'a#detail', 'a#pair', 'a#pair#detail'];
      expect(renderer.cacheSizes().clips).toBe(4);
      renderer.retainOnly(new Set(['a']), media);
      expect(kept[0]!.sort()).toEqual(loaded);
      expect(released).toEqual([]);
      if (end === 'release') {
        await renderer.renderFrame({ ...frame(after), frame: 60 }, media);
        expect(renderer.cacheSizes().clips).toBe(1);
      } else {
        renderer.retainOnly(new Set(['c']), media);
        expect(renderer.cacheSizes().clips).toBe(0);
      }
      expect(released.sort()).toEqual(loaded);
      expect(freed.filter((t) => t.size.join() === '1500,1100')).toHaveLength(2);
    }
  });
});

describe('putting a frame on the canvas', () => {
  it('clears it before copying: the clearing the browser owes after showing a frame would come later and leave it black', async () => {
    const { gl, calls } = recordingCard();
    const clip = photo('a', 'cover');
    const renderer = new FrameRenderer(gl, film([clip]));
    await renderer.renderFrame(frame(clip), pictures());
    await renderer.renderView(frame(clip), pictures(), { x: 0, y: 0, w: 1, h: 1, frameWidth: 960, frameHeight: 540, width: 960, height: 540 });
    calls.length = 0;
    renderer.present();
    renderer.presentView();
    expect(calls).toEqual(['clear', 'copy', 'clear', 'copy']);
    // several small pictures side by side: only the first one
    calls.length = 0;
    renderer.present(0);
    renderer.present(168);
    expect(calls).toEqual(['clear', 'copy', 'copy']);
  });
});
