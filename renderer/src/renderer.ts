import type { FrameState, PlanClip, RenderPlan } from './plan.js';
import { ensureTextFonts, ensureFontsFor } from './fonts.js';
import { drawTexts, textLayerKey } from './text.js';
import { drawMapFrame, PALETTES } from './map/mapDraw.js';
import { loadGeo } from './map/geoData.js';
import { loadTiles } from './map/tiles.js';
import { introTextAlpha, textLayout, windowAt } from './plan.js';
import { applyUniforms, buildFragmentShader, paramUniforms, VERTEX_SHADER } from './transitions.js';
import { getTransition } from './transitionLibrary.js';
import { BLUR } from './blur.js';

/** Where pixels come from. Export implements it with ffmpeg + files; the live preview can use WebCodecs. */
export interface MediaProvider {
  /** Decoded, upright image of a photo clip (loaded once per clip). */
  loadImage(clip: PlanClip): Promise<TexImageSource>;
  /** RGBA pixels (asset size) of a video clip at a local frame. */
  getVideoFrame(clip: PlanClip, localFrame: number): Promise<{ data: Uint8Array; width: number; height: number }>;
  /**
   * Optional, live preview: a decoded video element / bitmap to upload directly (no pixel copy through JS). Return null to fall back to
   * `getVideoFrame`. The source must show the clip at `localFrame` when this resolves.
   */
  getVideoSource?(clip: PlanClip, localFrame: number): Promise<{ source: TexImageSource; width: number; height: number } | null>;
  /** The clip is no longer needed. */
  release(clip: PlanClip): void;
  /** Hint: these clips start soon. */
  prefetch?(clips: PlanClip[]): void;
}

interface Target {
  fbo: WebGLFramebuffer;
  tex: WebGLTexture;
  width: number;
  height: number;
}

interface ClipTexture {
  tex: WebGLTexture;
  width: number;
  height: number;
  video: boolean;
}

const LAYER_FS = `#version 300 es
precision highp float;
uniform sampler2D uSrc;
uniform sampler2D uBlur;
uniform vec4 uWindow;
uniform float uSrcAspect;
uniform float uOutAspect;
uniform int uMode;
uniform float uBgGain;
uniform float uHasBg;
in vec2 _uv;
out vec4 o;
vec2 coverUv(vec2 q) {
  if (uSrcAspect > uOutAspect) {
    return vec2(0.5 + (q.x - 0.5) * uOutAspect / uSrcAspect, q.y);
  }
  return vec2(q.x, 0.5 + (q.y - 0.5) * uSrcAspect / uOutAspect);
}
void main() {
  vec2 pt = vec2(_uv.x, 1.0 - _uv.y);
  vec2 q = uWindow.xy + pt * uWindow.zw;
  if (uMode == 0) {
    vec2 uv = coverUv(q);
    o = texture(uSrc, vec2(uv.x, 1.0 - uv.y));
  } else if (uMode == 2) {
    // Opening slide backdrop: heavily blurred photo, darkened, with a soft vignette and the same dither as the blurred layout.
    vec3 base = vec3(0.055, 0.065, 0.085);
    vec3 bg = mix(base, texture(uBlur, vec2(q.x, 1.0 - q.y)).rgb * uBgGain, uHasBg);
    vec2 d = q - 0.5;
    bg *= 1.0 - 0.55 * dot(d, d);
    float n1 = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
    float n2 = fract(52.9829189 * fract(dot(gl_FragCoord.xy + vec2(47.0, 13.0), vec2(0.00583715, 0.06711056))));
    bg += (n1 + n2 - 1.0) * (1.5 / 255.0);
    o = vec4(bg, 1.0);
  } else {
    vec2 f = uSrcAspect > uOutAspect ? vec2(1.0, uOutAspect / uSrcAspect) : vec2(uSrcAspect / uOutAspect, 1.0);
    vec2 org = (1.0 - f) * 0.5;
    vec2 uv = (q - org) / f;
    vec4 bg = texture(uBlur, vec2(q.x, 1.0 - q.y));
    bg.rgb *= uBgGain;
    // Triangular dither (about 1.5 LSB) hides 8-bit banding of the smooth blur.
    // Interleaved gradient noise (no sin(): its precision is poor on some GPUs and leaves row-correlated patterns).
    float n1 = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
    float n2 = fract(52.9829189 * fract(dot(gl_FragCoord.xy + vec2(47.0, 13.0), vec2(0.00583715, 0.06711056))));
    bg.rgb += (n1 + n2 - 1.0) * (1.5 / 255.0);
    vec4 fg = texture(uSrc, vec2(uv.x, 1.0 - uv.y));
    bool inside = uv.x >= 0.0 && uv.x <= 1.0 && uv.y >= 0.0 && uv.y <= 1.0;
    o = inside ? fg : bg;
  }
  o.a = 1.0;
}
`;

// Cover-fit copy of the source into a small target (the mip chain of uSrc does the downsampling).
const COVER_FS = `#version 300 es
precision highp float;
uniform sampler2D uSrc;
uniform float uSrcAspect;
uniform float uOutAspect;
in vec2 _uv;
out vec4 o;
void main() {
  vec2 q = vec2(_uv.x, 1.0 - _uv.y);
  vec2 uv;
  if (uSrcAspect > uOutAspect) {
    uv = vec2(0.5 + (q.x - 0.5) * uOutAspect / uSrcAspect, q.y);
  } else {
    uv = vec2(q.x, 0.5 + (q.y - 0.5) * uSrcAspect / uOutAspect);
  }
  o = texture(uSrc, vec2(uv.x, 1.0 - uv.y));
}
`;

const BLUR_FS = `#version 300 es
precision highp float;
uniform sampler2D uTex;
uniform vec2 uStep;
in vec2 _uv;
out vec4 o;
void main() {
  vec4 c = texture(uTex, _uv) * 0.2270270270;
  c += texture(uTex, _uv + uStep * 1.3846153846) * 0.3162162162;
  c += texture(uTex, _uv - uStep * 1.3846153846) * 0.3162162162;
  c += texture(uTex, _uv + uStep * 3.2307692308) * 0.0702702703;
  c += texture(uTex, _uv - uStep * 3.2307692308) * 0.0702702703;
  o = c;
}
`;

// Straight-alpha overlay (text of the opening slide) blended over the layer.
const OVERLAY_FS = `#version 300 es
precision highp float;
uniform sampler2D uTex;
uniform float uAlpha;
in vec2 _uv;
out vec4 o;
void main() {
  vec4 t = texture(uTex, _uv);
  o = vec4(t.rgb, t.a * uAlpha);
}
`;

const POST_FS = `#version 300 es
precision highp float;
uniform sampler2D uScene;
uniform sampler2D uTitle;
uniform sampler2D uText;
uniform float uFade;
uniform float uTitleAlpha;
uniform float uTextOn;
in vec2 _uv;
out vec4 o;
void main() {
  vec3 c = texture(uScene, _uv).rgb;
  if (uTitleAlpha > 0.0) {
    vec4 t = texture(uTitle, _uv);
    c = mix(c, t.rgb, t.a * uTitleAlpha);
  }
  if (uTextOn > 0.0) {
    vec4 u = texture(uText, _uv);
    c = mix(c, u.rgb, u.a);
  }
  o = vec4(c * uFade, 1.0);
}
`;

export class FrameRenderer {
  readonly width: number;
  readonly height: number;
  /** Final frame target: rows are bottom-up (OpenGL order). */
  readonly output: Target;

  private readonly gl: WebGL2RenderingContext;
  private readonly plan: RenderPlan;
  private readonly vao: WebGLVertexArrayObject;
  private readonly layerProgram: WebGLProgram;
  private readonly coverProgram: WebGLProgram;
  private readonly blurProgram: WebGLProgram;
  private readonly postProgram: WebGLProgram;
  private readonly overlayProgram: WebGLProgram;
  private readonly transitionPrograms = new Map<string, WebGLProgram>();
  private readonly scene: Target;
  private readonly fromTarget: Target;
  private readonly toTarget: Target;
  private readonly blurA: Target;
  private readonly blurB: Target;
  private readonly clipTextures = new Map<string, ClipTexture>();
  private readonly loading = new Map<string, Promise<ClipTexture>>();
  private readonly titleTextures = new Map<string, WebGLTexture>();
  private readonly introTextures = new Map<string, WebGLTexture>();
  private readonly emptyTexture: WebGLTexture;
  private textCanvas: OffscreenCanvas | null = null;
  private textTexture: WebGLTexture | null = null;
  private textKey = '';
  private textHas = false;
  private mapCanvas: OffscreenCanvas | null = null;
  private readonly mapTextures = new Map<string, WebGLTexture>();

  constructor(gl: WebGL2RenderingContext, plan: RenderPlan) {
    this.gl = gl;
    this.plan = plan;
    this.width = plan.width;
    this.height = plan.height;
    const vao = gl.createVertexArray();
    if (!vao) {
      throw new Error('Cannot create a vertex array');
    }
    this.vao = vao;
    this.layerProgram = this.program(VERTEX_SHADER, LAYER_FS, 'layer');
    this.coverProgram = this.program(VERTEX_SHADER, COVER_FS, 'cover');
    this.blurProgram = this.program(VERTEX_SHADER, BLUR_FS, 'blur');
    this.postProgram = this.program(VERTEX_SHADER, POST_FS, 'post');
    this.overlayProgram = this.program(VERTEX_SHADER, OVERLAY_FS, 'overlay');
    this.scene = this.target(this.width, this.height);
    this.fromTarget = this.target(this.width, this.height);
    this.toTarget = this.target(this.width, this.height);
    this.output = this.target(this.width, this.height);
    const bw = Math.max(16, Math.round(this.width / BLUR.divisor));
    const bh = Math.max(16, Math.round(this.height / BLUR.divisor));
    // 16-bit float targets: several blur passes in 8 bits accumulate rounding error and show as banding.
    const half = gl.getExtension('EXT_color_buffer_float') !== null || gl.getExtension('EXT_color_buffer_half_float') !== null;
    this.blurA = this.target(bw, bh, half);
    this.blurB = this.target(bw, bh, half);
    this.emptyTexture = this.createTexture(1, 1, new Uint8Array([0, 0, 0, 0]));
  }

  /** Renders one frame into `this.output`. */
  async renderFrame(state: FrameState, media: MediaProvider): Promise<void> {
    if (state.title || state.layers.some((l) => l.clip.intro)) {
      await ensureTextFonts();
    }
    if (state.texts.length > 0) {
      await ensureFontsFor(state.texts.map((t) => t.text.item));
    }
    if (state.layers.some((l) => l.clip.map)) {
      const style = state.layers.find((l) => l.clip.map)?.clip.map?.style ?? 'classic';
      await ensureTextFonts([PALETTES[style]?.fontLabel ?? 'Plus Jakarta Sans', PALETTES[style]?.fontTitle ?? 'Plus Jakarta Sans']);
    }
    const gl = this.gl;
    gl.bindVertexArray(this.vao);
    gl.disable(gl.BLEND);
    gl.disable(gl.DEPTH_TEST);

    this.prefetchAhead(state, media);

    if (state.transition && state.layers.length === 2) {
      const [a, b] = state.layers;
      if (!a || !b) {
        throw new Error('Transition frame without two layers');
      }
      await this.drawLayer(a.clip, a.localFrame, this.fromTarget, media);
      await this.drawLayer(b.clip, b.localFrame, this.toTarget, media);
      this.drawTransition(state.transition.name, state.transition.params, state.progress);
    } else {
      const layer = state.layers[0];
      if (!layer) {
        throw new Error('Frame without layers');
      }
      await this.drawLayer(layer.clip, layer.localFrame, this.scene, media);
    }

    this.drawPost(state);
    this.release(state, media);
  }

  /** Copies the last rendered frame to the canvas this context belongs to (both use GL row order, so no flip). Live preview only. */
  present(): void {
    const gl = this.gl;
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.output.fbo);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null);
    gl.blitFramebuffer(0, 0, this.width, this.height, 0, 0, this.width, this.height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  }

  readPixelsSync(): Uint8Array {
    const gl = this.gl;
    const out = new Uint8Array(this.width * this.height * 4);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.output.fbo);
    gl.readPixels(0, 0, this.width, this.height, gl.RGBA, gl.UNSIGNED_BYTE, out);
    return out;
  }

  /** Compiles every transition once; returns the ones that fail (name -> message). */
  compileAllTransitions(names: string[]): Record<string, string> {
    const failures: Record<string, string> = {};
    for (const name of names) {
      try {
        this.transitionProgram(name);
      } catch (e) {
        failures[name] = e instanceof Error ? e.message : String(e);
      }
    }
    return failures;
  }

  // ---- drawing ----

  private async drawLayer(clip: PlanClip, localFrame: number, target: Target, media: MediaProvider): Promise<void> {
    const gl = this.gl;
    if (clip.intro) {
      await this.drawIntro(clip, clip.intro, localFrame, target, media);
      return;
    }
    if (clip.map) {
      await this.drawMapClip(clip, localFrame, target);
      return;
    }
    const tex = await this.textureFor(clip, localFrame, media);
    const win = windowAt(clip, localFrame);
    const srcAspect = tex.width / tex.height;
    const outAspect = this.width / this.height;
    const blur = clip.fit === 'contain-blur';

    if (blur) {
      this.drawBlurBackground(tex, srcAspect, outAspect);
    }

    this.bindTarget(target);
    gl.useProgram(this.layerProgram);
    this.bindTexture(0, tex.tex);
    this.bindTexture(1, blur ? this.blurA.tex : this.emptyTexture);
    gl.uniform1i(this.loc(this.layerProgram, 'uSrc'), 0);
    gl.uniform1i(this.loc(this.layerProgram, 'uBlur'), 1);
    gl.uniform4f(this.loc(this.layerProgram, 'uWindow'), win.x, win.y, win.w, win.h);
    gl.uniform1f(this.loc(this.layerProgram, 'uSrcAspect'), srcAspect);
    gl.uniform1f(this.loc(this.layerProgram, 'uOutAspect'), outAspect);
    gl.uniform1i(this.loc(this.layerProgram, 'uMode'), blur ? 1 : 0);
    gl.uniform1f(this.loc(this.layerProgram, 'uBgGain'), 0.78);
    gl.uniform1f(this.loc(this.layerProgram, 'uHasBg'), 1);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  /** Travel map: drawn with Canvas 2D from the bundled offline data, then composited like a photo. */
  private async drawMapClip(clip: PlanClip, localFrame: number, target: Target): Promise<void> {
    const gl = this.gl;
    const spec = clip.map;
    if (!spec) {
      return;
    }
    const geo = await loadGeo();
    if (!this.mapCanvas) {
      this.mapCanvas = new OffscreenCanvas(this.width, this.height);
    }
    const ctx = this.mapCanvas.getContext('2d');
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    const p = clip.frames <= 1 ? 1 : Math.min(1, Math.max(0, localFrame / (clip.frames - 1)));
    const tiles = spec.online ? await loadTiles(spec, this.width, this.height) : null;
    drawMapFrame(ctx, this.width, this.height, spec, p, geo, { tiles });
    let tex = this.mapTextures.get(clip.id);
    if (!tex) {
      const made = gl.createTexture();
      if (!made) {
        throw new Error('Cannot create a texture');
      }
      tex = made;
      this.mapTextures.set(clip.id, tex);
    }
    this.uploadCanvas(tex, this.mapCanvas);
    const outAspect = this.width / this.height;
    this.bindTarget(target);
    gl.useProgram(this.layerProgram);
    this.bindTexture(0, tex);
    this.bindTexture(1, this.emptyTexture);
    gl.uniform1i(this.loc(this.layerProgram, 'uSrc'), 0);
    gl.uniform1i(this.loc(this.layerProgram, 'uBlur'), 1);
    gl.uniform4f(this.loc(this.layerProgram, 'uWindow'), 0, 0, 1, 1);
    gl.uniform1f(this.loc(this.layerProgram, 'uSrcAspect'), outAspect);
    gl.uniform1f(this.loc(this.layerProgram, 'uOutAspect'), outAspect);
    gl.uniform1i(this.loc(this.layerProgram, 'uMode'), 0);
    gl.uniform1f(this.loc(this.layerProgram, 'uBgGain'), 1);
    gl.uniform1f(this.loc(this.layerProgram, 'uHasBg'), 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  /** Uploads a canvas into an existing texture (no mipmaps: the canvas has the size of the frame). */
  private uploadCanvas(tex: WebGLTexture, canvas: OffscreenCanvas): void {
    const gl = this.gl;
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, canvas.width, canvas.height, 0, gl.RGBA, gl.UNSIGNED_BYTE, canvas as unknown as TexImageSource);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  }

  /** The text layer of this frame (titles, captions, credits) as a transparent texture; null when no text is visible. */
  private textLayer(state: FrameState): WebGLTexture | null {
    const key = textLayerKey(this.width, this.height, state.texts);
    if (key === '') {
      return null;
    }
    if (!this.textCanvas) {
      this.textCanvas = new OffscreenCanvas(this.width, this.height);
    }
    if (!this.textTexture) {
      const made = this.gl.createTexture();
      if (!made) {
        throw new Error('Cannot create a texture');
      }
      this.textTexture = made;
    }
    if (key !== this.textKey) {
      const ctx = this.textCanvas.getContext('2d');
      if (!ctx) {
        throw new Error('2D canvas not available');
      }
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      ctx.clearRect(0, 0, this.width, this.height);
      this.textHas = drawTexts(ctx, this.width, this.height, state.texts);
      this.uploadCanvas(this.textTexture, this.textCanvas);
      this.textKey = key;
    }
    return this.textHas ? this.textTexture : null;
  }

  /** Forgets the cached text layer (the plan's texts were edited in place). */
  invalidateText(): void {
    this.textKey = '';
  }

  /** Opening slide: the first photo blurred a lot and darkened, with the place and the date on top. */
  private async drawIntro(clip: PlanClip, intro: NonNullable<PlanClip['intro']>, localFrame: number, target: Target, media: MediaProvider): Promise<void> {
    const gl = this.gl;
    const outAspect = this.width / this.height;
    let hasBg = 0;
    if (clip.asset) {
      const tex = await this.textureFor(clip, localFrame, media);
      this.drawBlurBackground(tex, tex.width / tex.height, outAspect, BLUR.introIterations);
      hasBg = 1;
    }
    // Text first: uploading its texture rebinds the active texture unit.
    const text = this.introTexture(intro.place ?? '', intro.date ?? '');
    this.bindTarget(target);
    gl.useProgram(this.layerProgram);
    this.bindTexture(0, this.emptyTexture);
    this.bindTexture(1, hasBg ? this.blurA.tex : this.emptyTexture);
    gl.uniform1i(this.loc(this.layerProgram, 'uSrc'), 0);
    gl.uniform1i(this.loc(this.layerProgram, 'uBlur'), 1);
    gl.uniform4f(this.loc(this.layerProgram, 'uWindow'), 0, 0, 1, 1);
    gl.uniform1f(this.loc(this.layerProgram, 'uSrcAspect'), outAspect);
    gl.uniform1f(this.loc(this.layerProgram, 'uOutAspect'), outAspect);
    gl.uniform1i(this.loc(this.layerProgram, 'uMode'), 2);
    gl.uniform1f(this.loc(this.layerProgram, 'uBgGain'), BLUR.introGain);
    gl.uniform1f(this.loc(this.layerProgram, 'uHasBg'), hasBg);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    const fps = this.plan.fps.num / this.plan.fps.den;
    const alpha = introTextAlpha(localFrame, fps);
    if (alpha > 0) {
      gl.enable(gl.BLEND);
      gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
      gl.useProgram(this.overlayProgram);
      this.bindTexture(0, text);
      gl.uniform1i(this.loc(this.overlayProgram, 'uTex'), 0);
      gl.uniform1f(this.loc(this.overlayProgram, 'uAlpha'), alpha);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.disable(gl.BLEND);
    }
  }

  private drawBlurBackground(tex: ClipTexture, srcAspect: number, outAspect: number, iterations: number = BLUR.iterations): void {
    const gl = this.gl;
    this.bindTarget(this.blurA);
    gl.useProgram(this.coverProgram);
    this.bindTexture(0, tex.tex);
    gl.uniform1i(this.loc(this.coverProgram, 'uSrc'), 0);
    gl.uniform1f(this.loc(this.coverProgram, 'uSrcAspect'), srcAspect);
    gl.uniform1f(this.loc(this.coverProgram, 'uOutAspect'), outAspect);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    gl.useProgram(this.blurProgram);
    gl.uniform1i(this.loc(this.blurProgram, 'uTex'), 0);
    // Step of exactly one texel: a wider step skips texels and lets texel-scale noise through (banding/checker).
    const sx = BLUR.stepTexels / this.blurA.width;
    const sy = BLUR.stepTexels / this.blurA.height;
    for (let i = 0; i < iterations; i++) {
      this.bindTarget(this.blurB);
      this.bindTexture(0, this.blurA.tex);
      gl.uniform2f(this.loc(this.blurProgram, 'uStep'), sx, 0);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      this.bindTarget(this.blurA);
      this.bindTexture(0, this.blurB.tex);
      gl.uniform2f(this.loc(this.blurProgram, 'uStep'), 0, sy);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    }
  }

  private drawTransition(name: string, params: Record<string, unknown>, progress: number): void {
    const gl = this.gl;
    const program = this.transitionProgram(name);
    this.bindTarget(this.scene);
    gl.useProgram(program);
    this.bindTexture(0, this.fromTarget.tex);
    this.bindTexture(1, this.toTarget.tex);
    gl.uniform1i(this.loc(program, '_from'), 0);
    gl.uniform1i(this.loc(program, '_to'), 1);
    gl.uniform1f(this.loc(program, 'progress'), progress);
    gl.uniform1f(this.loc(program, 'ratio'), this.width / this.height);
    applyUniforms(gl, program, paramUniforms(getTransition(name), params));
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  private drawPost(state: FrameState): void {
    const gl = this.gl;
    // Create the title texture first: uploading a texture rebinds the active texture unit.
    let titleTex = this.emptyTexture;
    let alpha = 0;
    if (state.title) {
      titleTex = this.titleTexture(state.title.title.text);
      alpha = state.title.alpha;
    }
    const textTex = this.textLayer(state);
    this.bindTarget(this.output);
    gl.useProgram(this.postProgram);
    this.bindTexture(0, this.scene.tex);
    this.bindTexture(1, titleTex);
    this.bindTexture(2, textTex ?? this.emptyTexture);
    gl.uniform1i(this.loc(this.postProgram, 'uScene'), 0);
    gl.uniform1i(this.loc(this.postProgram, 'uTitle'), 1);
    gl.uniform1i(this.loc(this.postProgram, 'uText'), 2);
    gl.uniform1f(this.loc(this.postProgram, 'uFade'), state.fade);
    gl.uniform1f(this.loc(this.postProgram, 'uTitleAlpha'), alpha);
    gl.uniform1f(this.loc(this.postProgram, 'uTextOn'), textTex ? 1 : 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  // ---- textures ----

  private async textureFor(clip: PlanClip, localFrame: number, media: MediaProvider): Promise<ClipTexture> {
    const gl = this.gl;
    if (clip.kind === 'photo') {
      const existing = this.clipTextures.get(clip.id);
      if (existing) {
        return existing;
      }
      let pending = this.loading.get(clip.id);
      if (!pending) {
        pending = (async () => {
          const image = await media.loadImage(clip);
          const width = (image as { width: number }).width;
          const height = (image as { height: number }).height;
          const tex = this.createTexture(width, height, image);
          const entry: ClipTexture = { tex, width, height, video: false };
          this.clipTextures.set(clip.id, entry);
          this.loading.delete(clip.id);
          return entry;
        })();
        this.loading.set(clip.id, pending);
      }
      return pending;
    }

    const live = media.getVideoSource ? await media.getVideoSource(clip, localFrame) : null;
    if (live) {
      let existing = this.clipTextures.get(clip.id);
      if (!existing || existing.width !== live.width || existing.height !== live.height) {
        if (existing) {
          gl.deleteTexture(existing.tex);
        }
        existing = { tex: this.createTexture(live.width, live.height, live.source), width: live.width, height: live.height, video: true };
        this.clipTextures.set(clip.id, existing);
        return existing;
      }
      gl.bindTexture(gl.TEXTURE_2D, existing.tex);
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
      gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, live.source);
      gl.generateMipmap(gl.TEXTURE_2D);
      return existing;
    }

    const frame = await media.getVideoFrame(clip, localFrame);
    let entry = this.clipTextures.get(clip.id);
    if (!entry || entry.width !== frame.width || entry.height !== frame.height) {
      if (entry) {
        gl.deleteTexture(entry.tex);
      }
      entry = { tex: this.createTexture(frame.width, frame.height, frame.data), width: frame.width, height: frame.height, video: true };
      this.clipTextures.set(clip.id, entry);
      return entry;
    }
    gl.bindTexture(gl.TEXTURE_2D, entry.tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, frame.width, frame.height, gl.RGBA, gl.UNSIGNED_BYTE, frame.data);
    gl.generateMipmap(gl.TEXTURE_2D);
    return entry;
  }

  private createTexture(width: number, height: number, source: TexImageSource | Uint8Array): WebGLTexture {
    const gl = this.gl;
    const tex = gl.createTexture();
    if (!tex) {
      throw new Error('Cannot create a texture');
    }
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    if (source instanceof Uint8Array) {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, source);
    } else {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, source);
    }
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return tex;
  }

  private titleTexture(text: string): WebGLTexture {
    const cached = this.titleTextures.get(text);
    if (cached) {
      return cached;
    }
    const canvas = new OffscreenCanvas(this.width, this.height);
    const ctx = canvas.getContext('2d');
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    ctx.clearRect(0, 0, this.width, this.height);
    const layout = textLayout(this.width, this.height);
    const bandTop = this.height * layout.titleBandStart;
    const band = ctx.createLinearGradient(0, bandTop, 0, this.height * Math.min(1, layout.titleBaseline + 0.12));
    band.addColorStop(0, 'rgba(0,0,0,0)');
    band.addColorStop(1, 'rgba(0,0,0,0.55)');
    ctx.fillStyle = band;
    ctx.fillRect(0, bandTop, this.width, this.height - bandTop);
    let size = Math.round(layout.ref * 0.075);
    ctx.font = `600 ${size}px "Plus Jakarta Sans", "Noto Sans", "DejaVu Sans", sans-serif`;
    while (ctx.measureText(text).width > this.width * layout.maxTextWidth && size > 12) {
      size -= 2;
      ctx.font = `600 ${size}px "Plus Jakarta Sans", "Noto Sans", "DejaVu Sans", sans-serif`;
    }
    ctx.textAlign = 'left';
    ctx.textBaseline = 'alphabetic';
    ctx.shadowColor = 'rgba(0,0,0,0.6)';
    ctx.shadowBlur = size * 0.2;
    ctx.fillStyle = '#ffffff';
    ctx.fillText(text, this.width * 0.08, this.height * layout.titleBaseline);
    const tex = this.createTexture(this.width, this.height, canvas as unknown as TexImageSource);
    this.titleTextures.set(text, tex);
    return tex;
  }

  /** Place (large, bold) and date (smaller) centred in the title-safe area, white with a soft shadow, on a transparent canvas. */
  private introTexture(place: string, date: string): WebGLTexture {
    const key = `${place}\u0000${date}`;
    const cached = this.introTextures.get(key);
    if (cached) {
      return cached;
    }
    const w = this.width;
    const h = this.height;
    const ref = textLayout(w, h).ref;
    const canvas = new OffscreenCanvas(w, h);
    const ctx = canvas.getContext('2d');
    if (!ctx) {
      throw new Error('2D canvas not available');
    }
    ctx.clearRect(0, 0, w, h);
    const family = '"Plus Jakarta Sans", "Noto Sans", "DejaVu Sans", sans-serif';
    const maxWidth = w * 0.78; // inside the 90 % title-safe width with a margin
    const maxLines = 2;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'alphabetic';

    // Place: as large as fits on one line; below a minimum size it wraps on spaces (two lines at most).
    const fontAt = (px: number, weight: number): string => `${weight} ${px}px ${family}`;
    const placeMin = Math.round(ref * 0.06);
    let placeSize = Math.round(ref * 0.12);
    let placeLines: string[] = place ? [place] : [];
    const fits = (lines: string[]): boolean => lines.every((l) => ctx.measureText(l).width <= maxWidth);
    ctx.font = fontAt(placeSize, 700);
    while (place && !fits(placeLines) && placeSize > placeMin) {
      placeSize -= 2;
      ctx.font = fontAt(placeSize, 700);
    }
    if (place && !fits(placeLines)) {
      placeLines = wrapText(ctx, place, maxWidth, maxLines);
      placeSize = Math.round(ref * 0.085);
      ctx.font = fontAt(placeSize, 700);
      while (!fits(placeLines) && placeSize > 12) {
        placeSize -= 2;
        ctx.font = fontAt(placeSize, 700);
      }
    }

    let dateSize = Math.round(Math.min(placeSize * 0.4, ref * 0.052));
    dateSize = Math.max(dateSize, Math.round(ref * 0.034));
    ctx.font = fontAt(dateSize, 400);
    while (date && ctx.measureText(date).width > maxWidth && dateSize > 12) {
      dateSize -= 2;
      ctx.font = fontAt(dateSize, 400);
    }

    const lineHeight = placeSize * 1.12;
    const gap = place && date ? placeSize * 0.42 : 0;
    const ruleHeight = place && date ? Math.max(2, Math.round(ref * 0.003)) : 0;
    const ruleGap = ruleHeight ? placeSize * 0.3 : 0;
    const blockHeight =
      (placeLines.length ? lineHeight * placeLines.length : 0) + (date ? gap + ruleHeight + ruleGap + dateSize : 0);
    // Optical centre: a little above the geometric centre.
    let y = h * 0.48 - blockHeight / 2;
    const cx = w / 2;

    ctx.fillStyle = '#ffffff';
    ctx.shadowColor = 'rgba(0,0,0,0.55)';
    ctx.shadowBlur = placeSize * 0.18;
    ctx.shadowOffsetY = placeSize * 0.04;
    ctx.font = fontAt(placeSize, 700);
    for (const line of placeLines) {
      y += lineHeight;
      ctx.fillText(line, cx, y - (lineHeight - placeSize) * 0.4);
    }
    if (date) {
      y += gap - (placeLines.length ? (lineHeight - placeSize) * 0.4 : 0);
      if (ruleHeight) {
        const ruleWidth = Math.round(w * 0.045);
        ctx.shadowBlur = 0;
        ctx.shadowOffsetY = 0;
        ctx.fillStyle = 'rgba(255,255,255,0.75)';
        ctx.fillRect(cx - ruleWidth / 2, y, ruleWidth, ruleHeight);
        y += ruleHeight + ruleGap;
        ctx.fillStyle = '#ffffff';
      }
      ctx.shadowColor = 'rgba(0,0,0,0.5)';
      ctx.shadowBlur = dateSize * 0.3;
      ctx.shadowOffsetY = dateSize * 0.05;
      ctx.font = fontAt(dateSize, 400);
      ctx.fillText(date, cx, y + dateSize * 0.9);
    }
    const tex = this.createTexture(w, h, canvas as unknown as TexImageSource);
    this.introTextures.set(key, tex);
    return tex;
  }

  private prefetchAhead(state: FrameState, media: MediaProvider): void {
    if (!media.prefetch) {
      return;
    }
    const fps = this.plan.fps.num / this.plan.fps.den;
    const horizon = state.frame + Math.round(fps * 2);
    const upcoming = this.plan.clips.filter((c) => c.startFrame > state.frame && c.startFrame <= horizon);
    media.prefetch(upcoming);
  }

  /** Live preview: frees the textures of every clip whose id is not in `keep` (after a seek, clips far from the playhead). */
  retainOnly(keep: Set<string>, media: MediaProvider): void {
    const gl = this.gl;
    for (const clip of this.plan.clips) {
      const entry = this.clipTextures.get(clip.id);
      if (entry && !keep.has(clip.id)) {
        gl.deleteTexture(entry.tex);
        this.clipTextures.delete(clip.id);
        media.release(clip);
      }
      const mapTex = this.mapTextures.get(clip.id);
      if (mapTex && !keep.has(clip.id)) {
        gl.deleteTexture(mapTex);
        this.mapTextures.delete(clip.id);
      }
    }
  }

  /** Free textures of clips that are over. */
  private release(state: FrameState, media: MediaProvider): void {
    const gl = this.gl;
    for (const clip of this.plan.clips) {
      if (clip.startFrame + clip.frames < state.frame - 2) {
        const entry = this.clipTextures.get(clip.id);
        if (entry) {
          gl.deleteTexture(entry.tex);
          this.clipTextures.delete(clip.id);
          media.release(clip);
        }
      }
    }
  }

  // ---- GL helpers ----

  private target(width: number, height: number, half = false): Target {
    const gl = this.gl;
    const tex = gl.createTexture();
    const fbo = gl.createFramebuffer();
    if (!tex || !fbo) {
      throw new Error('Cannot create a render target');
    }
    gl.bindTexture(gl.TEXTURE_2D, tex);
    if (half) {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA16F, width, height, 0, gl.RGBA, gl.HALF_FLOAT, null);
    } else {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    }
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0);
    if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) {
      throw new Error('Incomplete framebuffer');
    }
    return { fbo, tex, width, height };
  }

  private bindTarget(target: Target): void {
    const gl = this.gl;
    gl.bindFramebuffer(gl.FRAMEBUFFER, target.fbo);
    gl.viewport(0, 0, target.width, target.height);
  }

  private bindTexture(unit: number, tex: WebGLTexture): void {
    const gl = this.gl;
    gl.activeTexture(gl.TEXTURE0 + unit);
    gl.bindTexture(gl.TEXTURE_2D, tex);
  }

  private uniformCache = new Map<WebGLProgram, Map<string, WebGLUniformLocation | null>>();

  private loc(program: WebGLProgram, name: string): WebGLUniformLocation | null {
    let map = this.uniformCache.get(program);
    if (!map) {
      map = new Map();
      this.uniformCache.set(program, map);
    }
    if (!map.has(name)) {
      map.set(name, this.gl.getUniformLocation(program, name));
    }
    return map.get(name) ?? null;
  }

  private transitionProgram(name: string): WebGLProgram {
    let program = this.transitionPrograms.get(name);
    if (!program) {
      program = this.program(VERTEX_SHADER, buildFragmentShader(getTransition(name)), `transition ${name}`);
      this.transitionPrograms.set(name, program);
    }
    return program;
  }

  private program(vs: string, fs: string, label: string): WebGLProgram {
    const gl = this.gl;
    const compile = (type: number, src: string): WebGLShader => {
      const shader = gl.createShader(type);
      if (!shader) {
        throw new Error('Cannot create a shader');
      }
      gl.shaderSource(shader, src);
      gl.compileShader(shader);
      if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) {
        const log = gl.getShaderInfoLog(shader) ?? '';
        gl.deleteShader(shader);
        throw new Error(`Shader compile error in ${label}: ${log}`);
      }
      return shader;
    };
    const program = gl.createProgram();
    if (!program) {
      throw new Error('Cannot create a program');
    }
    const v = compile(gl.VERTEX_SHADER, vs);
    const f = compile(gl.FRAGMENT_SHADER, fs);
    gl.attachShader(program, v);
    gl.attachShader(program, f);
    gl.linkProgram(program);
    gl.deleteShader(v);
    gl.deleteShader(f);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
      const log = gl.getProgramInfoLog(program) ?? '';
      gl.deleteProgram(program);
      throw new Error(`Program link error in ${label}: ${log}`);
    }
    return program;
  }
}

/** Greedy word wrap into at most `maxLines` lines (the last line takes the rest). */
function wrapText(ctx: OffscreenCanvasRenderingContext2D, text: string, maxWidth: number, maxLines: number): string[] {
  const words = text.split(/\s+/);
  const lines: string[] = [];
  let line = '';
  for (const word of words) {
    const candidate = line ? `${line} ${word}` : word;
    if (line && ctx.measureText(candidate).width > maxWidth && lines.length < maxLines - 1) {
      lines.push(line);
      line = word;
    } else {
      line = candidate;
    }
  }
  lines.push(line);
  return lines;
}
