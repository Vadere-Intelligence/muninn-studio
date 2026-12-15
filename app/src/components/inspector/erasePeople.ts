// "Personas" of "Borrar objetos": the people the server found in the photo (Florence-2 + SAM 2, see erase.people), which one a click lands on,
// and the selection of whole people. Pure functions, so the editor stays small and they can be tested without a window.
import type { ErasePoint } from 'muninn-renderer';

export interface Box {
  x: number;
  y: number;
  w: number;
  h: number;
}

/** How SAM 2 selects one whole person: their box and clicks (torso in, neighbours out). Sent back as is in `erase.select`'s `people`. */
export interface PersonPrompt {
  box: Box;
  points: ErasePoint[];
}

/** A person of the photo as `erase.people` returns them. */
export interface FoundPerson extends PersonPrompt {
  /** SVG path in 0..1 of the photo ("M x,y L x,y … Z", one sub-path per piece). */
  outline: string;
  /** Share of the photo the person covers (0..1). */
  coverage: number;
}

export interface PeopleReply {
  people: FoundPerson[];
  seconds: number;
}

/** Margin around a person (pixels of a 1024 px long side): hair, shoes and the shadow of the edge go with them. The usual is 6. */
export const PEOPLE_GROW = 12;

type Pt = [number, number];

/** The closed rings of an outline path. */
export function parseOutline(path: string): Pt[][] {
  const rings: Pt[][] = [];
  let ring: Pt[] = [];
  for (const m of path.matchAll(/([MLZ])\s*(?:(-?[\d.]+)\s*,\s*(-?[\d.]+))?/g)) {
    const cmd = m[1];
    if (cmd === 'M') {
      if (ring.length > 0) {
        rings.push(ring);
      }
      ring = [];
    }
    if ((cmd === 'M' || cmd === 'L') && m[2] !== undefined && m[3] !== undefined) {
      ring.push([Number(m[2]), Number(m[3])]);
    }
    if (cmd === 'Z' && ring.length > 0) {
      rings.push(ring);
      ring = [];
    }
  }
  if (ring.length > 0) {
    rings.push(ring);
  }
  return rings;
}

/** True when (x, y) is inside the outline (even-odd over all its rings). */
export function insideOutline(path: string, x: number, y: number): boolean {
  let inside = false;
  for (const ring of parseOutline(path)) {
    for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
      const [xi, yi] = ring[i] as Pt;
      const [xj, yj] = ring[j] as Pt;
      if (yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi) + xi) {
        inside = !inside;
      }
    }
  }
  return inside;
}

/**
 * The person a click at (x, y) means, or -1. Inside an outline wins over inside a box only; of several, the smallest (a child held in front of a
 * parent is picked on the child, the parent around it).
 */
export function personAt(people: readonly FoundPerson[], x: number, y: number): number {
  const smallest = (hits: number[]): number => hits.reduce((best, i) => (best < 0 || (people[i]?.coverage ?? 1) < (people[best]?.coverage ?? 1) ? i : best), -1);
  const inOutline = people.flatMap((p, i) => (p.outline && insideOutline(p.outline, x, y) ? [i] : []));
  if (inOutline.length > 0) {
    return smallest(inOutline);
  }
  const inBox = people.flatMap((p, i) => (x >= p.box.x && x <= p.box.x + p.box.w && y >= p.box.y && y <= p.box.y + p.box.h ? [i] : []));
  return smallest(inBox);
}

const sameBox = (a: Box, b: Box): boolean => Math.abs(a.x - b.x) < 1e-6 && Math.abs(a.y - b.y) < 1e-6 && Math.abs(a.w - b.w) < 1e-6 && Math.abs(a.h - b.h) < 1e-6;

/** True when the person is in the selection. */
export function isChosen(chosen: readonly PersonPrompt[], person: PersonPrompt): boolean {
  return chosen.some((c) => sameBox(c.box, person.box));
}

/** The selection with the person added, or taken out when they were already in it. */
export function togglePerson(chosen: readonly PersonPrompt[], person: PersonPrompt): PersonPrompt[] {
  return isChosen(chosen, person) ? chosen.filter((c) => !sameBox(c.box, person.box)) : [...chosen, { box: person.box, points: person.points }];
}

/** The people of the selection that were marked with a box by hand (the detector did not find them): they have no outline. */
export function markedByHand(chosen: readonly PersonPrompt[], found: readonly FoundPerson[]): PersonPrompt[] {
  return chosen.filter((c) => !isChosen(found, c));
}

/** The person marked by hand whose box a click at (x, y) lands on (the smallest of several), or null. */
export function handPersonAt(chosen: readonly PersonPrompt[], found: readonly FoundPerson[], x: number, y: number): PersonPrompt | null {
  const hits = markedByHand(chosen, found).filter((p) => x >= p.box.x && x <= p.box.x + p.box.w && y >= p.box.y && y <= p.box.y + p.box.h);
  return hits.reduce<PersonPrompt | null>((best, p) => (best === null || p.box.w * p.box.h < best.box.w * best.box.h ? p : best), null);
}

/** A person the detector missed, marked with a box drawn by hand: SAM 2 takes the box alone. Null for a box too small to be a person. */
export function personFromBox(box: Box): PersonPrompt | null {
  return box.w * box.h < 0.0004 ? null : { box, points: [] };
}
