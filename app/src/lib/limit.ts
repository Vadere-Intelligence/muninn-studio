/**
 * Runs at most `max` tasks at a time. Waiting tasks start newest first (`lifo`): when a long list is scrolled, the rows on screen now
 * were asked for last and must not wait behind the thousands that scrolled by.
 */
export function createLimiter(max: number, lifo = true): <T>(task: () => Promise<T>) => Promise<T> {
  let running = 0;
  const waiting: (() => void)[] = [];

  const pump = (): void => {
    while (running < max && waiting.length > 0) {
      const start = lifo ? waiting.pop() : waiting.shift();
      start?.();
    }
  };

  return <T>(task: () => Promise<T>): Promise<T> =>
    new Promise<T>((resolve, reject) => {
      waiting.push(() => {
        running++;
        task()
          .then(resolve, reject)
          .finally(() => {
            running--;
            pump();
          });
      });
      pump();
    });
}
