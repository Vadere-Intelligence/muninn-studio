// GPU side of the overlay layer: one full-frame shader pass per overlay (scissored to the box it can touch) that reads the frame drawn so far from a
// copy of the target. Reading the backdrop is what makes the blend modes and the soft shadow possible without any fixed-function blending.

import { drawBounds, OVERLAY_FS, type OverlayDraw } from './overlay.js';

export interface PassTarget {
  fbo: WebGLFramebuffer;
  tex: WebGLTexture;
  width: number;
  height: number;
}

export interface PassHost {
  program(vs: string, fs: string, label: string): WebGLProgram;
  /** A full-frame RGBA8 target the pass may use as a scratch copy. */
  scratch: PassTarget;
  bindTarget(target: PassTarget): void;
  bindTexture(unit: number, tex: WebGLTexture): void;
  loc(program: WebGLProgram, name: string): WebGLUniformLocation | null;
  vertexShader: string;
}

export class OverlayPass {
  private program: WebGLProgram | null = null;

  constructor(
    private readonly gl: WebGL2RenderingContext,
    private readonly host: PassHost,
  ) {}

  /** Draws `draw` over `target`, reading the picture from `tex`. */
  paint(target: PassTarget, draw: OverlayDraw, tex: WebGLTexture): void {
    if (draw.alpha <= 0.001) {
      return;
    }
    const gl = this.gl;
    const host = this.host;
    const W = target.width;
    const H = target.height;
    const box = drawBounds(draw, W, H);
    if (box.w <= 0 || box.h <= 0) {
      return;
    }
    const program = (this.program ??= host.program(host.vertexShader, OVERLAY_FS, 'overlay layer'));
    const glY = H - (box.y + box.h);

    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, target.fbo);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, host.scratch.fbo);
    gl.blitFramebuffer(box.x, glY, box.x + box.w, glY + box.h, box.x, glY, box.x + box.w, glY + box.h, gl.COLOR_BUFFER_BIT, gl.NEAREST);

    host.bindTarget(target);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(box.x, glY, box.w, box.h);
    gl.useProgram(program);
    host.bindTexture(0, host.scratch.tex);
    host.bindTexture(1, tex);
    const L = (name: string): WebGLUniformLocation | null => host.loc(program, name);
    gl.uniform1i(L('uDst'), 0);
    gl.uniform1i(L('uSrc'), 1);
    gl.uniform2f(L('uFrame'), W, H);
    gl.uniform2f(L('uCenter'), draw.cx, draw.cy);
    gl.uniform2f(L('uSize'), Math.max(1, draw.w), Math.max(1, draw.h));
    gl.uniform1f(L('uRot'), draw.rot);
    gl.uniform1f(L('uAlpha'), draw.alpha);
    gl.uniform1f(L('uSrcAspect'), draw.srcAspect);
    gl.uniform1i(L('uFit'), draw.fit);
    gl.uniform2f(L('uFocus'), draw.focus[0], draw.focus[1]);
    gl.uniform1f(L('uZoom'), draw.zoom);
    gl.uniform4f(L('uWin'), draw.win[0], draw.win[1], draw.win[2], draw.win[3]);
    gl.uniform1f(L('uRadius'), draw.radius);
    gl.uniform1i(L('uShape'), draw.shape);
    gl.uniform1f(L('uFeather'), draw.feather);
    gl.uniform4f(L('uGradient'), draw.gradient?.[0] ?? 0, draw.gradient?.[1] ?? 0, draw.gradient?.[2] ?? 0, draw.gradient?.[3] ?? 1);
    gl.uniform1i(L('uGradientOn'), draw.gradient ? 1 : 0);
    gl.uniform1f(L('uBorder'), draw.border);
    gl.uniform3f(L('uBorderColor'), draw.borderColor[0], draw.borderColor[1], draw.borderColor[2]);
    gl.uniform1f(L('uShadow'), draw.shadow);
    gl.uniform2f(L('uShadowOffset'), draw.shadowOffset[0], draw.shadowOffset[1]);
    gl.uniform1f(L('uShadowBlur'), Math.max(0.5, draw.shadowBlur));
    gl.uniform1f(L('uPolaroid'), draw.polaroid);
    gl.uniform1i(L('uKeyMode'), draw.keyMode);
    gl.uniform3f(L('uKeyColor'), draw.keyColor[0], draw.keyColor[1], draw.keyColor[2]);
    gl.uniform1f(L('uKeyTol'), draw.keyTolerance);
    gl.uniform1f(L('uKeySoft'), draw.keySoftness);
    gl.uniform1f(L('uKeySpill'), draw.keySpill);
    gl.uniform1i(L('uKeyInvert'), draw.keyInvert ? 1 : 0);
    gl.uniform1i(L('uBlend'), draw.blend);
    gl.uniform1i(L('uCutOn'), draw.cut ? 1 : 0);
    gl.uniform3f(L('uCut'), draw.cut?.[0] ?? 0, draw.cut?.[1] ?? 0, draw.cut?.[2] ?? 0);
    gl.uniform1i(L('uBlurMode'), draw.blurMode);
    gl.uniform1f(L('uBlurPx'), Math.max(1, draw.blurPx));
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.disable(gl.SCISSOR_TEST);
  }
}
