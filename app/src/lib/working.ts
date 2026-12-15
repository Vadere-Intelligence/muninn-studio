import { useSyncExternalStore } from 'react';

// Every slow operation that changes the film (or the app's files) says so in one place, and `WorkingOverlay` shows it over the whole window: the
// person sees that Muninn is working and cannot start something else on top. Quick operations never show: the notice waits WORKING_DELAY_MS.

/** An operation shorter than this shows nothing (a notice that flashes is worse than none). */
export const WORKING_DELAY_MS = 300;
/**
 * The wait of a change the screen shows already (a slider of the look is drawn while it moves): a notice over the window between one slider and the
 * next would stop who is trying them, so only a wait that is really long is told.
 */
export const WORKING_DELAY_SEEN_MS = 1000;
/** Once shown, the notice stays at least this long, so it can be read. */
export const WORKING_MIN_MS = 400;

export interface WorkingInfo {
  title: string;
  /** What it is doing now (a file, a stage). */
  detail?: string | null;
  /** Progress when it can be measured. */
  done?: number | null;
  total?: number | null;
  /** Gives the person a way out of an operation that can be stopped. */
  onCancel?: (() => void) | null;
}

export interface WorkingHandle {
  update: (change: Partial<WorkingInfo>) => void;
  end: () => void;
}

interface Job {
  kind: string;
  info: WorkingInfo;
  due: boolean;
  timer: ReturnType<typeof setTimeout>;
}

const jobs = new Set<Job>();
const listeners = new Set<() => void>();
let shown: WorkingInfo | null = null;
let shownAt = 0;
let hiding: ReturnType<typeof setTimeout> | null = null;

function emit(): void {
  listeners.forEach((l) => l());
}

function refresh(): void {
  // the newest of the operations that have lasted long enough
  let job = [...jobs].filter((j) => j.due).at(-1);
  if (!job && shown && hiding === null) {
    // one operation that starts another (the server changes the film, then the preview gets the change) is one wait: the notice does not blink
    job = [...jobs].at(-1);
    if (job) {
      job.due = true;
    }
  }
  if (job) {
    if (hiding !== null) {
      clearTimeout(hiding);
      hiding = null;
    }
    if (!shown) {
      shownAt = Date.now();
    }
    shown = job.info;
  } else if (shown && hiding === null) {
    const left = shownAt + WORKING_MIN_MS - Date.now();
    if (left <= 0) {
      shown = null;
    } else {
      hiding = setTimeout(() => {
        hiding = null;
        shown = null;
        emit();
      }, left);
    }
  }
  emit();
}

/** Says that a slow operation has started. `end` must always be called (use `runWorking` when there is one promise to wait for). */
export function beginWorking(info: WorkingInfo, kind = 'work', delay = WORKING_DELAY_MS): WorkingHandle {
  const job: Job = {
    kind,
    info,
    due: false,
    timer: setTimeout(() => {
      job.due = true;
      refresh();
    }, delay),
  };
  jobs.add(job);
  emit();
  return {
    update: (change) => {
      if (jobs.has(job)) {
        job.info = { ...job.info, ...change };
        if (job.due) {
          refresh();
        }
      }
    },
    end: () => {
      if (jobs.delete(job)) {
        clearTimeout(job.timer);
        refresh();
      }
    },
  };
}

/** Shows the notice while `run` works (nothing when it takes less than WORKING_DELAY_MS). The result and the errors are the caller's. */
export async function runWorking<T>(info: WorkingInfo, run: (handle: WorkingHandle) => Promise<T>): Promise<T> {
  const handle = beginWorking(info);
  try {
    return await run(handle);
  } finally {
    handle.end();
  }
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** What the notice shows now; null when it is hidden. */
export function shownWorking(): WorkingInfo | null {
  return shown;
}

export function useShownWorking(): WorkingInfo | null {
  return useSyncExternalStore(subscribe, shownWorking);
}

/** True while the notice is still up only so that it can be read: the operation ended and what comes after it (a dialog, say) may be opening. */
export function useWorkingOver(): boolean {
  return useSyncExternalStore(subscribe, () => hiding !== null);
}

/** True from the first moment an operation of this kind starts until it ends, also while the notice is not shown yet. */
export function useWorkingKind(kind: string): boolean {
  return useSyncExternalStore(subscribe, () => [...jobs].some((j) => j.kind === kind));
}
