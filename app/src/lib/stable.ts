import { useCallback, useRef } from 'react';

/** The same function for the whole life of the component, always running the latest version of `action`. For event handlers given to memoised lists: a new handler does not draw every row again. */
export function useStable<A extends unknown[], R>(action: (...args: A) => R): (...args: A) => R {
  const latest = useRef(action);
  latest.current = action;
  return useCallback((...args: A) => latest.current(...args), []);
}
