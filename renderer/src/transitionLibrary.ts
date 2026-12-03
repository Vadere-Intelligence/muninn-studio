import { TRANSITION_LIBRARY } from './transitions.generated.js';
import type { TransitionDef } from './transitions.js';

const byName = new Map<string, TransitionDef>(TRANSITION_LIBRARY.map((t) => [t.name, t]));
const custom = new Map<string, TransitionDef>();

/** Imported transitions ("Mis efectos"): known to this renderer by their `user:<name>` id. */
export function registerTransition(def: TransitionDef): void {
  custom.set(def.name, def);
}

export function listTransitions(): TransitionDef[] {
  return TRANSITION_LIBRARY;
}

export function getTransition(name: string): TransitionDef {
  const def = byName.get(name) ?? custom.get(name);
  if (!def) {
    throw new Error(`Unknown transition '${name}'`);
  }
  return def;
}

const masks = new Map<string, string>();

/** Files of the masks the film's transitions use, by transition name (the plan's `transitionMasks`; the picker adds the ones it previews). */
export function registerTransitionMasks(map: Record<string, string> | null | undefined): void {
  for (const [name, file] of Object.entries(map ?? {})) {
    masks.set(name, file);
  }
}

export function getTransitionMask(name: string): string | null {
  return masks.get(name) ?? null;
}
