// Shaders the user imported ("Mis efectos"): the plan carries the ones a film uses, the app also feeds the picker previews with them.
import { customEffectSource, parseShaderParams, setCustomEffect, type ShaderParam } from './effects.js';
import { withoutComments } from './shaderText.js';
import { registerTransition, registerTransitionMasks } from './transitionLibrary.js';
import type { ParamType } from './transitions.js';

export interface CustomShader {
  /** `user:<name>` */
  id: string;
  kind: 'transition' | 'effect';
  /** Spanish display name. */
  label?: string | null;
  /** The code as the user wrote it (gl-transitions `vec4 transition(vec2 uv)` or an effect's `vec4 effect(vec2 uv)`). */
  glsl: string;
  /** Transitions only: image file (absolute path) of the mask a luma transition imported from a picture uses. */
  mask?: string | null;
}

export function registerCustomShaders(list: CustomShader[] | null | undefined): void {
  for (const shader of list ?? []) {
    if (shader.kind === 'transition') {
      if (shader.mask) {
        registerTransitionMasks({ [shader.id]: shader.mask });
      }
      const params: ShaderParam[] = parseShaderParams(shader.glsl);
      registerTransition({
        name: shader.id,
        license: 'user',
        author: 'user',
        labelEs: shader.label ?? shader.id,
        family: 'Mis efectos',
        tags: [],
        params: Object.fromEntries(params.map((p) => [p.name, { type: p.type as ParamType, default: p.default }])),
        glsl: withoutComments(shader.glsl) ?? '',
      });
    } else {
      setCustomEffect(shader.id, customEffectSource(shader.glsl, parseShaderParams(shader.glsl)));
    }
  }
}
