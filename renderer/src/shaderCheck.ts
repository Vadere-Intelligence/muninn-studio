import { registerCustomShaders, type CustomShader } from './customShaders.js';
import { rtext } from './locale.js';
import { customEffectFor } from './effects.js';
import { layerFs } from './renderer.js';
import { getTransition } from './transitionLibrary.js';
import { buildFragmentShader, VERTEX_SHADER } from './transitions.js';

/** Compiles an imported shader in a throwaway WebGL2 context and returns the compiler's complaint (null = it compiles). */
export function shaderCompileError(shader: CustomShader): string | null {
  registerCustomShaders([shader]);
  const canvas = typeof OffscreenCanvas !== 'undefined' ? new OffscreenCanvas(4, 4) : document.createElement('canvas');
  const gl = canvas.getContext('webgl2') as WebGL2RenderingContext | null;
  if (!gl) {
    return null;
  }
  const fragment = shader.kind === 'transition' ? buildFragmentShader(getTransition(shader.id)) : layerFs(customEffectFor(shader.id));
  const message = programError(gl, VERTEX_SHADER, fragment);
  gl.getExtension('WEBGL_lose_context')?.loseContext();
  return message;
}

/**
 * Compiles both shaders and links them, as the renderer does: an error that only shows at link time (a function declared and never defined, say) would otherwise pass
 * the check and the shader would be silently dropped when the film is drawn. Returns the first error line of the log, or null.
 */
export function programError(gl: WebGL2RenderingContext, vertex: string, fragment: string): string | null {
  const firstError = (log: string | null): string => {
    const lines = (log ?? '').split('\n').map((l) => l.trim()).filter(Boolean);
    return lines.find((l) => l.includes('ERROR')) ?? lines[0] ?? rtext('noCompile');
  };
  const shaders: WebGLShader[] = [];
  let message: string | null = null;
  for (const [type, source] of [
    [gl.VERTEX_SHADER, vertex],
    [gl.FRAGMENT_SHADER, fragment],
  ] as [number, string][]) {
    const s = gl.createShader(type);
    if (!s) {
      continue;
    }
    gl.shaderSource(s, source);
    gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) {
      message ??= firstError(gl.getShaderInfoLog(s));
    }
    shaders.push(s);
  }
  if (message === null && shaders.length === 2) {
    const program = gl.createProgram();
    if (program) {
      for (const s of shaders) {
        gl.attachShader(program, s);
      }
      gl.linkProgram(program);
      if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
        message = firstError(gl.getProgramInfoLog(program));
      }
      gl.deleteProgram(program);
    }
  }
  for (const s of shaders) {
    gl.deleteShader(s);
  }
  return message;
}
