// What the main process asks the disk for, without ever waiting for it: a folder on a network drive or a sleeping disk can take seconds to answer,
// and a main process that waits makes the desktop say that Muninn «is not responding». Free of Electron imports so the unit tests can load it.
import { promises as fs } from 'node:fs';
import path from 'node:path';

/** How long an entry of a list may take to say whether it is still there; after that it is taken for present. */
export const EXISTS_WAIT_MS = 1000;

/** Whether a file is there. A disk that does not answer in time is not a file that has gone. */
export async function stillThere(file: string, waitMs = EXISTS_WAIT_MS, stat: (file: string) => Promise<unknown> = fs.stat): Promise<boolean> {
  let timer: NodeJS.Timeout | undefined;
  const late = new Promise<boolean>((resolve) => {
    timer = setTimeout(() => resolve(true), waitMs);
  });
  try {
    return await Promise.race([stat(file).then(() => true, () => false), late]);
  } finally {
    clearTimeout(timer);
  }
}

/** Writes JSON next to the file and renames it, so a crash in the middle never leaves half a file. */
export async function writeJson(file: string, value: unknown): Promise<void> {
  await fs.mkdir(path.dirname(file), { recursive: true });
  const temp = `${file}.${process.pid}.tmp`;
  await fs.writeFile(temp, JSON.stringify(value, null, 2));
  await fs.rename(temp, file);
}

/** Runs tasks one after the other: two changes of the same file never read the same old copy. */
export function inOrder(): <T>(task: () => Promise<T>) => Promise<T> {
  let last: Promise<unknown> = Promise.resolve();
  return <T>(task: () => Promise<T>): Promise<T> => {
    const run = last.then(task, task);
    last = run.catch(() => undefined);
    return run;
  };
}
