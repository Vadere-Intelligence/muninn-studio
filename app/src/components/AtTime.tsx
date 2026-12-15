import * as React from 'react';
import { clock as clockText } from '@/lib/format';
import { useClock, useClockValue, type ClockStore } from '@/lib/playhead';

/**
 * Draws its children with the time of the playhead: only this part of the screen follows the clock while the film plays. `step` (seconds) makes a big
 * panel follow it in steps; `follow` false leaves it still (its content does not use the time).
 */
export function AtTime({ clock, follow = true, step = 0, children }: { clock: ClockStore; follow?: boolean; step?: number; children: (time: number) => React.ReactNode }): React.JSX.Element {
  useClockValue(clock, (time) => (!follow ? 0 : step > 0 ? Math.floor(time / step) : time));
  return <>{children(clock.get())}</>;
}

/** The thin line that marks the playhead over a lane as long as the film; `inset` is the room (CSS pixels) that something else takes at the right. */
export function PlayheadLine({ clock, duration, inset = 0, className }: { clock: ClockStore; duration: number; inset?: number; className: string }): React.JSX.Element {
  const share = Math.min(1, useClock(clock) / Math.max(1, duration));
  return <span aria-hidden="true" className={className} style={{ left: inset > 0 ? `calc((100% - ${inset}px) * ${share})` : `${share * 100}%` }} />;
}

/** «0:12 / 3:40» beside the play button. */
export function PlayTime({ clock, duration }: { clock: ClockStore; duration: number }): React.JSX.Element {
  return (
    <span className="shrink-0 text-sm tabular text-muted-foreground">
      <span className="text-foreground">{clockText(useClock(clock))}</span> / {clockText(duration)}
    </span>
  );
}
