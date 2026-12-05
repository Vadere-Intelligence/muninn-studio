import { registerCustomShaders, shaderCompileError, type CustomShader } from 'muninn-renderer';
import { useCallback, useEffect, useState } from 'react';
import { registerUserLabels } from './edit';
import { rpc } from './rpc';
import { t } from './i18n';

/** A transition or image effect the user imported ("Mis efectos"). `id` is `user:<name>`. */
export interface UserShader {
  id: string;
  kind: 'transition' | 'effect';
  label: string;
  glsl: string;
  /** Transitions made from a picture: the mask file. */
  mask?: string | null;
}

const listeners = new Set<() => void>();
let cache: UserShader[] | null = null;

function adopt(list: UserShader[]): UserShader[] {
  cache = list;
  registerCustomShaders(list as CustomShader[]);
  registerUserLabels(list);
  listeners.forEach((l) => l());
  return list;
}

/** The imported shaders (registered with the renderer so previews can draw them). */
export async function loadUserShaders(force = false): Promise<UserShader[]> {
  if (cache && !force) {
    return cache;
  }
  const r = await rpc<{ shaders: UserShader[] }>('shaders.list', {}).promise;
  return adopt(r.shaders);
}

/** Asks for a .glsl file, stores it and checks that it compiles. Returns null when the person cancels; throws a Spanish message when the code is not accepted. */
export async function importShader(): Promise<UserShader | null> {
  const file = await window.muninn.pickShader();
  if (!file) {
    return null;
  }
  const r = await rpc<{ shader: UserShader }>('shaders.import', { path: file }).promise;
  // A picture becomes a luma transition made by the server: nothing of the user's code to compile.
  const problem = r.shader.mask ? null : shaderCompileError(r.shader as CustomShader);
  if (problem) {
    await rpc('shaders.delete', { id: r.shader.id }).promise;
    throw new Error(t('inspector.shaders.noCompile', { problem }));
  }
  await loadUserShaders(true);
  return r.shader;
}

export async function removeShader(id: string): Promise<void> {
  await rpc('shaders.delete', { id }).promise;
  await loadUserShaders(true);
}

/** The imported shaders of one kind, kept up to date after imports and removals. */
export function useUserShaders(kind: UserShader['kind']): UserShader[] {
  const [list, setList] = useState<UserShader[]>(() => (cache ?? []).filter((s) => s.kind === kind));
  const refresh = useCallback(() => setList((cache ?? []).filter((s) => s.kind === kind)), [kind]);
  useEffect(() => {
    listeners.add(refresh);
    void loadUserShaders().then(refresh, () => undefined);
    return () => {
      listeners.delete(refresh);
    };
  }, [refresh]);
  return list;
}
