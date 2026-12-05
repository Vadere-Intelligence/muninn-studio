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
  let message: string | null = null;
  const sources: [number, string][] = [
    [gl.VERTEX_SHADER, VERTEX_SHADER],
    [gl.FRAGMENT_SHADER, fragment],
  ];
  for (const [type, source] of sources) {
    const s = gl.createShader(type);
    if (!s) {
      continue;
    }
    gl.shaderSource(s, source);
    gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) {
      message = (gl.getShaderInfoLog(s) ?? rtext('noCompile')).split('\n').find((l) => l.includes('ERROR')) ?? rtext('noCompile');
    }
    gl.deleteShader(s);
  }
  gl.getExtension('WEBGL_lose_context')?.loseContext();
  return message;
}
