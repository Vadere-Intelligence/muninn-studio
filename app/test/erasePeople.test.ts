import { describe, expect, it } from 'vitest';
import { handPersonAt, insideOutline, isChosen, markedByHand, parseOutline, PEOPLE_GROW, personAt, personFromBox, togglePerson, type FoundPerson } from '../src/components/inspector/erasePeople';
import { DEFAULT_GROW } from '../src/components/inspector/EraseEditor';

const square = (x0: number, y0: number, x1: number, y1: number): string => `M${x0},${y0}L${x1},${y0}L${x1},${y1}L${x0},${y1}Z`;

const person = (x: number, y: number, w: number, h: number, outline = square(x, y, x + w, y + h)): FoundPerson => ({
  box: { x, y, w, h },
  points: [{ x: x + w / 2, y: y + h * 0.35, add: true }],
  outline,
  coverage: w * h,
});

describe('"Personas" in "Borrar objetos"', () => {
  it('reads the rings of an outline path', () => {
    const rings = parseOutline(`${square(0.1, 0.1, 0.2, 0.2)}${square(0.5, 0.5, 0.6, 0.7)}`);
    expect(rings).toHaveLength(2);
    expect(rings[0]).toEqual([
      [0.1, 0.1],
      [0.2, 0.1],
      [0.2, 0.2],
      [0.1, 0.2],
    ]);
    expect(rings[1]?.[2]).toEqual([0.6, 0.7]);
    expect(parseOutline('')).toEqual([]);
  });

  it('knows whether a point is inside an outline, piece by piece', () => {
    const path = `${square(0.1, 0.1, 0.2, 0.2)}${square(0.5, 0.5, 0.6, 0.7)}`;
    expect(insideOutline(path, 0.15, 0.15)).toBe(true);
    expect(insideOutline(path, 0.55, 0.6)).toBe(true);
    expect(insideOutline(path, 0.3, 0.3)).toBe(false);
    // an L-shaped person: the gap between the legs is not them
    const legs = 'M0.1,0.1L0.4,0.1L0.4,0.9L0.3,0.9L0.3,0.5L0.2,0.5L0.2,0.9L0.1,0.9Z';
    expect(insideOutline(legs, 0.15, 0.8)).toBe(true);
    expect(insideOutline(legs, 0.25, 0.8)).toBe(false);
  });

  it('picks the person under the click, the smallest when they overlap, and the box when the outline misses', () => {
    const parent = person(0.1, 0.1, 0.5, 0.8);
    const child = person(0.3, 0.5, 0.15, 0.3);
    const thin = person(0.7, 0.1, 0.2, 0.8, square(0.78, 0.1, 0.82, 0.9));
    const people = [parent, child, thin];
    expect(personAt(people, 0.15, 0.2)).toBe(0);
    expect(personAt(people, 0.35, 0.6)).toBe(1);
    expect(personAt(people, 0.8, 0.5)).toBe(2);
    // inside the box but beside the thin outline: still that person
    expect(personAt(people, 0.72, 0.5)).toBe(2);
    expect(personAt(people, 0.95, 0.95)).toBe(-1);
    expect(personAt([], 0.5, 0.5)).toBe(-1);
  });

  it('toggles people in the selection by their box and keeps only their prompt', () => {
    const a = person(0.1, 0.1, 0.3, 0.8);
    const b = person(0.5, 0.1, 0.3, 0.8);
    let chosen = togglePerson([], a);
    expect(chosen).toEqual([{ box: a.box, points: a.points }]);
    expect(chosen[0]).not.toHaveProperty('outline');
    chosen = togglePerson(chosen, b);
    expect(chosen).toHaveLength(2);
    expect(isChosen(chosen, a)).toBe(true);
    chosen = togglePerson(chosen, a);
    expect(isChosen(chosen, a)).toBe(false);
    expect(isChosen(chosen, b)).toBe(true);
  });

  it('takes a hand-drawn box as a person unless it is a speck', () => {
    expect(personFromBox({ x: 0.2, y: 0.2, w: 0.2, h: 0.5 })).toEqual({ box: { x: 0.2, y: 0.2, w: 0.2, h: 0.5 }, points: [] });
    expect(personFromBox({ x: 0.2, y: 0.2, w: 0.01, h: 0.01 })).toBeNull();
  });

  it('gives whole people a wider margin than the usual one', () => {
    expect(PEOPLE_GROW).toBeGreaterThan(DEFAULT_GROW);
    expect(PEOPLE_GROW).toBeLessThanOrEqual(24);
  });
});

describe('a person marked with a box by hand (R1-23)', () => {
  const found: FoundPerson[] = [{ box: { x: 0, y: 0, w: 0.2, h: 0.5 }, points: [], outline: 'M 0,0 L 0.2,0 L 0.2,0.5 Z', coverage: 0.05 }];
  const hand = personFromBox({ x: 0.5, y: 0.2, w: 0.3, h: 0.6 })!;

  it('is told apart from the people found, and a click on its box finds it again', () => {
    const chosen = togglePerson(togglePerson([], found[0]!), hand);
    expect(markedByHand(chosen, found)).toEqual([hand]);
    expect(handPersonAt(chosen, found, 0.6, 0.5)).toEqual(hand);
    expect(handPersonAt(chosen, found, 0.1, 0.1)).toBeNull();
    // the click takes them out of the selection
    expect(togglePerson(chosen, handPersonAt(chosen, found, 0.6, 0.5)!)).toHaveLength(1);
  });
});
