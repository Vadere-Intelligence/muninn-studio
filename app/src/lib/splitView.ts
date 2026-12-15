import { useSyncExternalStore } from 'react';

/**
 * The before / after divider of the photo being edited (0..1 of the frame's width, null when it is off).
 *
 * The «Antes / después» button and the «Divisor» slider live in the look editor, and the handle that drags the line lives over the
 * picture (the preview and the big photo editor): both read and write this one value, so the slider and the handle always agree.
 *
 * The before / after of one step of the retouch history uses the same divider and handle: `step` says which step is compared (null: the
 * whole look, the «Antes / después» button). There is one comparison at a time: starting one ends the other, and turning the divider off
 * ends both (R1-6).
 */
export const SPLIT_MIN = 0.02;
export const SPLIT_MAX = 1;

type Listener = () => void;

let value: number | null = null;
let step: string | null = null;
const listeners = new Set<Listener>();

function notify(): void {
  for (const l of [...listeners]) {
    l();
  }
}

/** A divider position kept inside the usable range (a line at 0 would hide the «before» half completely). */
export function clampSplit(v: number): number {
  if (!Number.isFinite(v)) {
    return 0.5;
  }
  return Math.min(SPLIT_MAX, Math.max(SPLIT_MIN, v));
}

/** Where the divider goes for a pointer at `clientX` over a box starting at `left` and `width` pixels wide. */
export function splitFromPointer(clientX: number, left: number, width: number): number {
  return width > 0 ? clampSplit((clientX - left) / width) : 0.5;
}

/** One keyboard step of the handle: arrows move 2 %, with Shift 10 %; Home and End go to the edges. */
export function splitFromKey(current: number, key: string, shift = false): number | null {
  const step = shift ? 0.1 : 0.02;
  if (key === 'ArrowLeft' || key === 'ArrowDown') {
    return clampSplit(current - step);
  }
  if (key === 'ArrowRight' || key === 'ArrowUp') {
    return clampSplit(current + step);
  }
  if (key === 'Home') {
    return SPLIT_MIN;
  }
  if (key === 'End') {
    return SPLIT_MAX;
  }
  return null;
}

export function getSplit(): number | null {
  return value;
}

export function setSplit(next: number | null | ((prev: number | null) => number | null)): void {
  const raw = typeof next === 'function' ? next(value) : next;
  const v = raw === null ? null : clampSplit(raw);
  if (v === value) {
    return;
  }
  value = v;
  if (v === null) {
    step = null;
  }
  notify();
}

/** The retouch step being compared with the divider, or null (the whole look, or no comparison). */
export function getCompareStep(): string | null {
  return step;
}

/**
 * Compares one step of the retouch history (`id`) with the divider over the picture, or the whole look again (null). A step comparison
 * turns the divider on where it was (in the middle when it was off).
 */
export function setCompareStep(id: string | null): void {
  if (id === step && (id === null || value !== null)) {
    return;
  }
  step = id;
  if (id !== null && value === null) {
    value = 0.5;
  }
  notify();
}

/** Ends a comparison of a step: the divider goes off too, as it was turned on for it. */
export function stopCompareStep(): void {
  if (step === null) {
    return;
  }
  step = null;
  value = null;
  notify();
}

export function subscribeSplit(listener: Listener): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** The divider as React state: `[value, set]`. */
export function useSplitView(): [number | null, typeof setSplit] {
  const v = useSyncExternalStore(subscribeSplit, getSplit, getSplit);
  return [v, setSplit];
}

/** The step being compared as React state. */
export function useCompareStep(): string | null {
  return useSyncExternalStore(subscribeSplit, getCompareStep, getCompareStep);
}
