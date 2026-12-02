// Three-way merge of two versions of the same JSON document (the project) that both started from `base`.
// Used when a long server operation (adding photos, joining a panorama, Auto look...) answers with a project computed from an older
// version while the user kept editing: the server's changes are replayed on top of the user's instead of overwriting them.

type Json = unknown;

function isObject(v: Json): v is Record<string, Json> {
  return typeof v === 'object' && v !== null && !Array.isArray(v);
}

/** Structural equality of two JSON values (same reference first: the client shares structure between versions). */
export function deepEqual(a: Json, b: Json): boolean {
  if (a === b) {
    return true;
  }
  if (Array.isArray(a)) {
    if (!Array.isArray(b) || a.length !== b.length) {
      return false;
    }
    for (let i = 0; i < a.length; i++) {
      if (!deepEqual(a[i], b[i])) {
        return false;
      }
    }
    return true;
  }
  if (isObject(a)) {
    if (!isObject(b)) {
      return false;
    }
    const ka = Object.keys(a).filter((k) => a[k] !== undefined);
    const kb = Object.keys(b).filter((k) => b[k] !== undefined);
    if (ka.length !== kb.length) {
      return false;
    }
    for (const k of ka) {
      if (!deepEqual(a[k], b[k])) {
        return false;
      }
    }
    return true;
  }
  return false;
}

function idOf(v: Json): string | null {
  return isObject(v) && typeof v.id === 'string' ? v.id : null;
}

/** Arrays whose items all carry a unique string id (clips, texts, overlays, songs...) are merged item by item. */
function keyed(...arrays: Json[][]): boolean {
  for (const arr of arrays) {
    const seen = new Set<string>();
    for (const item of arr) {
      const id = idOf(item);
      if (id === null || seen.has(id)) {
        return false;
      }
      seen.add(id);
    }
  }
  return arrays.some((a) => a.length > 0);
}

function sameOrder(a: string[], b: string[]): boolean {
  const inB = new Set(b);
  const inA = new Set(a);
  const fa = a.filter((x) => inB.has(x));
  const fb = b.filter((x) => inA.has(x));
  return fa.length === fb.length && fa.every((x, i) => x === fb[i]);
}

function mergeKeyed(base: Json[], ours: Json[], theirs: Json[]): Json[] {
  const byId = (arr: Json[]): Map<string, Json> => new Map(arr.map((x) => [idOf(x)!, x]));
  const b = byId(base);
  const o = byId(ours);
  const t = byId(theirs);
  const baseIds = base.map((x) => idOf(x)!);
  const ourIds = ours.map((x) => idOf(x)!);
  const theirIds = theirs.map((x) => idOf(x)!);
  // Removed by either side: gone. Added by either side: kept.
  const alive = (id: string): boolean => !(b.has(id) && (!o.has(id) || !t.has(id)));
  // The order of the side that reordered wins (the user's when both did); the other side's new items go after their predecessor there.
  const weReordered = !sameOrder(baseIds, ourIds);
  const primary = weReordered || sameOrder(baseIds, theirIds) ? ourIds : theirIds;
  const secondary = primary === ourIds ? theirIds : ourIds;
  const order = primary.filter(alive);
  for (let i = 0; i < secondary.length; i++) {
    const id = secondary[i]!;
    if (order.includes(id) || !alive(id)) {
      continue;
    }
    let at = 0;
    for (let k = i - 1; k >= 0; k--) {
      const p = order.indexOf(secondary[k]!);
      if (p >= 0) {
        at = p + 1;
        break;
      }
    }
    order.splice(at, 0, id);
  }
  return order.map((id) => {
    const inBase = b.get(id);
    const inOurs = o.get(id);
    const inTheirs = t.get(id);
    if (inOurs !== undefined && inTheirs !== undefined) {
      return inBase === undefined ? inOurs : merge3(inBase, inOurs, inTheirs);
    }
    return inOurs ?? inTheirs;
  });
}

/**
 * Merges `theirs` (the server's answer, computed from `base`) into `ours` (what the user has now, also derived from `base`).
 * Objects merge key by key and arrays of items with ids item by item; where both sides changed the same value, the user's wins.
 */
export function merge3<T>(base: T, ours: T, theirs: T): T {
  if (ours === base || deepEqual(ours, base)) {
    return theirs;
  }
  if (theirs === base || deepEqual(theirs, base)) {
    return ours;
  }
  if (Array.isArray(base) && Array.isArray(ours) && Array.isArray(theirs)) {
    return (keyed(base, ours, theirs) ? mergeKeyed(base, ours, theirs) : ours) as T;
  }
  if (isObject(base) && isObject(ours) && isObject(theirs)) {
    const out: Record<string, Json> = {};
    for (const k of new Set([...Object.keys(ours), ...Object.keys(theirs), ...Object.keys(base)])) {
      const v = merge3(base[k], ours[k], theirs[k]);
      if (v !== undefined) {
        out[k] = v;
      }
    }
    return out as T;
  }
  return ours;
}
