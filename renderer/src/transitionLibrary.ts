import { TRANSITION_LIBRARY } from './transitions.generated.js';
import type { TransitionDef } from './transitions.js';

const byName = new Map<string, TransitionDef>(TRANSITION_LIBRARY.map((t) => [t.name, t]));

export function listTransitions(): TransitionDef[] {
  return TRANSITION_LIBRARY;
}

export function getTransition(name: string): TransitionDef {
  const def = byName.get(name);
  if (!def) {
    throw new Error(`Unknown transition '${name}'`);
  }
  return def;
}
