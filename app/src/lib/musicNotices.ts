// What the editor says after the engine has put the film together on other songs: things that are right but that nobody would expect.

import { toast } from 'sonner';
import { visibleSeconds } from './edit';
import { trackOf } from './audio';
import type { Film } from './types';

/** A photo that lasts this much more or less than before is seen to. */
const SEEN = 0.3;

/** The film gives its photos the length that suits the songs: not a fixed one, nor the one of a fit («Alargar la película», «Ajustar a la música»), which is asked for. */
export function photosFollowSongs(film: Film): boolean {
  return film.timedTo?.arranged === true && film.timing.photoSeconds === 'auto' && !film.timing.fitToMusic && !film.timing.fitStamp;
}

/** The first change of songs of a finished film has given the photos nobody has set by hand other lengths. */
export function photosHaveNewLengths(was: Film, now: Film): boolean {
  if (was.id !== now.id || was.timedTo?.arranged || !photosFollowSongs(now)) {
    return false;
  }
  const lengths = new Map(was.tracks.visual.map((c, i) => [c.id, visibleSeconds(was, i)]));
  return now.tracks.visual.some((c, i) => c.kind !== 'video' && !c.durationLocked && Math.abs((lengths.get(c.id) ?? Infinity) - visibleSeconds(now, i)) > SEEN && lengths.has(c.id));
}

/** What there is on the screen of other notices: one that stays, one on its way out (it takes a moment to go), or nothing. */
export function otherNotices(): 'staying' | 'leaving' | 'none' {
  return toast.getToasts().length > 0 ? 'staying' : document.querySelector('[data-sonner-toast]') ? 'leaving' : 'none';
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
