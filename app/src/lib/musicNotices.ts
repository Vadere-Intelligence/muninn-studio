// What the editor says after the engine has put the film together on other songs: things that are right but that nobody would expect.

import { visibleSeconds } from './edit';
import { trackOf } from './audio';
import type { Film } from './types';

/** A photo that lasts this much more or less than before is seen to. */
const SEEN = 0.3;

/** The first change of songs of a finished film has given the photos nobody has set by hand other lengths (not in a fit, which is asked for to do that). */
export function photosHaveNewLengths(was: Film, now: Film): boolean {
  if (was.id !== now.id || was.timedTo?.arranged || !now.timedTo?.arranged || now.timing.fitToMusic || now.timing.fitStamp) {
    return false;
  }
  const lengths = new Map(was.tracks.visual.map((c, i) => [c.id, visibleSeconds(was, i)]));
  return now.tracks.visual.some((c, i) => c.kind !== 'video' && !c.durationLocked && Math.abs((lengths.get(c.id) ?? Infinity) - visibleSeconds(now, i)) > SEEN && lengths.has(c.id));
}

/** The voices do not fit in the film one after another, so the engine has left some of them talking at once (not the ones somebody put one over the other). */
export function voicesAtOnce(film: Film): boolean {
  if (!film.timedTo?.arranged) {
    return false;
  }
  let end = 0;
  let placed = true;
  for (const v of [...(trackOf(film, 'voice')?.clips ?? [])].sort((a, b) => a.start - b.start)) {
    const byEngine = !!v.hook && Math.abs(v.hook.start - v.start) < 0.002;
    if (placed && byEngine && !v.hook!.to.startsWith('clip/') && v.start < end - 0.05) {
      return true;
    }
    placed = byEngine;
    end = Math.max(end, v.start + v.duration);
  }
  return false;
}
