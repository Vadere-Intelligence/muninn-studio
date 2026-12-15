import type { EraseOp } from 'muninn-renderer';

/**
 * The state of the «Borrar objetos» dialog as an undo history, so that removals can be chained («Seguir quitando») and undone one by one.
 *
 * A step is what the dialog shows: the selection being made (`sel` and the server's answer `reply`), the before / after of trying it (`pair`)
 * and the removals already kept in this dialog (`chain`), each with the result it left. The picture to select on is the last result of the
 * chain, so a second object is chosen on the photo without the first one.
 */
export interface ChainLink<P> {
  op: EraseOp;
  /** Before / after once this removal (and the ones before it) is done; `after` is the picture the next selection is made on. */
  pair: P;
}

export interface EraseStep<S, R, P> {
  sel: S;
  reply: R | null;
  pair: P | null;
  /**
   * The removal exactly as it made `pair` (margin, quality, variant and id when it was tried). «Aplicar» and «Seguir quitando» keep this one,
   * never one rebuilt from the controls as they are now: after an undo they may have moved (R1-10).
   */
  op?: EraseOp | null;
  chain: ChainLink<P>[];
}

export interface EraseHistory<S, R, P> {
  past: EraseStep<S, R, P>[];
  now: EraseStep<S, R, P>;
  future: EraseStep<S, R, P>[];
}

export function startHistory<S, R, P>(empty: S): EraseHistory<S, R, P> {
  return { past: [], now: { sel: empty, reply: null, pair: null, chain: [] }, future: [] };
}

/** A new step the person can undo (a click, a stroke, «Empezar de nuevo», «Seguir quitando»). */
export function record<S, R, P>(h: EraseHistory<S, R, P>, next: EraseStep<S, R, P>): EraseHistory<S, R, P> {
  return { past: [...h.past, h.now], now: next, future: [] };
}

/** Changes the current step without a new undo step (the server's answer to a selection, the result of «Quitar», «Volver a la selección»). */
export function patchNow<S, R, P>(h: EraseHistory<S, R, P>, patch: Partial<EraseStep<S, R, P>>): EraseHistory<S, R, P> {
  return { ...h, now: { ...h.now, ...patch } };
}

/** The selection changes: what was tried with the old one goes away (its result no longer matches). */
export function withSelection<S, R, P>(h: EraseHistory<S, R, P>, sel: S): EraseHistory<S, R, P> {
  return record(h, { ...h.now, sel, reply: null, pair: null, op: null });
}

export function undo<S, R, P>(h: EraseHistory<S, R, P>): EraseHistory<S, R, P> {
  const last = h.past[h.past.length - 1];
  return last ? { past: h.past.slice(0, -1), now: last, future: [h.now, ...h.future] } : h;
}

export function redo<S, R, P>(h: EraseHistory<S, R, P>): EraseHistory<S, R, P> {
  const next = h.future[0];
  return next ? { past: [...h.past, h.now], now: next, future: h.future.slice(1) } : h;
}

/**
 * «Seguir quitando»: the removal just tried is kept and the person selects the next object on the result. Nothing happens without a result.
 */
export function keepRemoving<S, R, P>(h: EraseHistory<S, R, P>, empty: S): EraseHistory<S, R, P> {
  const { pair, op } = h.now;
  if (!pair || !op) {
    return h;
  }
  return record(h, { sel: empty, reply: null, pair: null, op: null, chain: [...h.now.chain, { op, pair }] });
}

/** The removals kept in this dialog, in order. */
export function chainOps<S, R, P>(step: EraseStep<S, R, P>): EraseOp[] {
  return step.chain.map((l) => l.op);
}

/** The result the next selection is made on (null: the photo as it was when the dialog opened). */
export function chainResult<S, R, P>(step: EraseStep<S, R, P>): P | null {
  return step.chain[step.chain.length - 1]?.pair ?? null;
}

/** What «Aplicar» adds to the photo: the chained removals plus the one on screen when it has a result (as it was made). */
export function opsToApply<S, R, P>(step: EraseStep<S, R, P>): EraseOp[] {
  const kept = chainOps(step);
  return step.pair && step.op ? [...kept, step.op] : kept;
}

/** A selection is on screen that has not been removed yet («Quitar» not pressed): «Aplicar» leaves it out, and says so (R1-9). */
export function pendingSelection<S, R, P>(step: EraseStep<S, R, P>, hasSelection: boolean): boolean {
  return !step.pair && hasSelection;
}

/**
 * The picture «Borrar objetos» shows and works on: the result of the removals kept in the dialog, else the result of the photo's own removals
 * (the dialog opens on it, R1-7), else the photo. `null` while that result is still being made: no click or stroke is taken then, since it would
 * land on a picture nobody sees yet (R2-10).
 */
export function erasePicture(chained: string | null, opened: { status: 'none' | 'loading' | 'ready' | 'failed'; after?: string }, photo: string | null): string | null {
  if (chained) {
    return chained;
  }
  if (opened.status === 'ready' && opened.after) {
    return opened.after;
  }
  return opened.status === 'loading' ? null : photo;
}
