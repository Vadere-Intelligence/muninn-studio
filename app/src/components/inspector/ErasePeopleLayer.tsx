import * as React from 'react';
import type { EraseOp } from 'muninn-renderer';
import { useEffect, useRef, useState } from 'react';
import { friendlyError } from '@/lib/errors';
import { rpc } from '@/lib/rpc';
import { isChosen, markedByHand, type FoundPerson, type PeopleReply, type PersonPrompt } from './erasePeople';

export type PeopleState = { status: 'idle' } | { status: 'finding' } | { status: 'ready'; people: FoundPerson[]; seconds: number } | { status: 'failed'; error: string };

/** The people of the photo, asked once the "Personas" tool is opened (the server keeps them per photo, so going back is instant). */
export function usePeople(source: string, enabled: boolean, removals: readonly EraseOp[] = []): PeopleState {
  const [state, setState] = useState<PeopleState>({ status: 'idle' });
  // people are found on the photo without the removals already made: someone removed is not offered again (R1-7)
  const removalsKey = JSON.stringify(removals.map((r) => r.id));
  const removalsRef = useRef(removals);
  removalsRef.current = removals;
  useEffect(() => {
    if (!enabled) {
      return;
    }
    let alive = true;
    setState({ status: 'finding' });
    const call = rpc<PeopleReply>('erase.people', { source, removals: removalsRef.current.length > 0 ? removalsRef.current : undefined });
    call.promise.then(
      (r) => alive && setState({ status: 'ready', people: r.people, seconds: r.seconds }),
      (e: unknown) => alive && setState({ status: 'failed', error: friendlyError(e) }),
    );
    return () => {
      alive = false;
    };
  }, [source, enabled, removalsKey]);
  return state;
}

/** Outline of every person over the photo: dashed white when free, solid accent when chosen, brighter under the pointer. Draws only; the stage takes the clicks. */
export function PeopleLayer({ people, chosen, hover }: { people: readonly FoundPerson[]; chosen: readonly PersonPrompt[]; hover: number }): React.JSX.Element {
  return (
    <svg className="pointer-events-none absolute inset-0 size-full" viewBox="0 0 1 1" preserveAspectRatio="none" data-testid="erase-people">
      {people.map((p, i) => {
        const on = isChosen(chosen, p);
        const over = i === hover;
        return (
          <path
            key={`${p.box.x},${p.box.y}`}
            d={p.outline}
            fill={on ? 'rgba(255,45,85,0.18)' : over ? 'rgba(255,255,255,0.18)' : 'transparent'}
            stroke={on ? 'rgb(255,45,85)' : 'white'}
            strokeOpacity={on || over ? 1 : 0.8}
            strokeWidth={over ? 3 : 2}
            strokeDasharray={on ? undefined : '6 4'}
            vectorEffect="non-scaling-stroke"
            fillRule="evenodd"
            data-testid={`erase-person-${i}`}
            data-chosen={on ? 'true' : 'false'}
          />
        );
      })}
      {markedByHand(chosen, people).map((p) => (
        // a person marked with a box by hand has no outline: their box is drawn, and a click on it takes them out (R1-23)
        <rect
          key={`hand-${p.box.x},${p.box.y}`}
          x={p.box.x}
          y={p.box.y}
          width={p.box.w}
          height={p.box.h}
          fill="rgba(255,45,85,0.18)"
          stroke="rgb(255,45,85)"
          strokeWidth={2}
          vectorEffect="non-scaling-stroke"
          data-testid="erase-person-hand"
        />
      ))}
    </svg>
  );
}
