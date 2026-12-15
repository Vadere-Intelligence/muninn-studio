import { useEffect, useState } from 'react';
import { WORKING_DELAY_MS } from './working';

/** True once `busy` has lasted long enough to be told: what answers at once never makes a spinner flash. */
export function useLasting(busy: boolean, after = WORKING_DELAY_MS): boolean {
  const [lasting, setLasting] = useState(false);
  useEffect(() => {
    if (!busy) {
      return;
    }
    const timer = window.setTimeout(() => setLasting(true), after);
    return () => {
      window.clearTimeout(timer);
      setLasting(false);
    };
  }, [busy, after]);
  return busy && lasting;
}
