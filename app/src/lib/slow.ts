import { useEffect, useState } from 'react';
import { WORKING_DELAY_MS } from './working';

/** True while `active`, but only once it has lasted: what is quick never makes a spinner or a grey block flash. */
export function useSlow(active: boolean, delayMs = WORKING_DELAY_MS): boolean {
  const [slow, setSlow] = useState(false);
  useEffect(() => {
    if (!active) {
      setSlow(false);
      return;
    }
    const timer = window.setTimeout(() => setSlow(true), delayMs);
    return () => window.clearTimeout(timer);
  }, [active, delayMs]);
  return active && slow;
}
