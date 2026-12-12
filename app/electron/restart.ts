// Starting Muninn again from the page (`app:restart`), e.g. when the graphics stopped working and a fresh process brings them back.
// Kept free of Electron imports so the unit tests can load it; main.ts passes the real calls.

export interface RestartSteps {
  /** What the normal quit does on the way out (cancel the model download, stop the engine): `exit` skips the quit events. */
  cleanups: (() => void)[];
  /** `app.relaunch()`: a new instance starts once this one has gone. */
  relaunch: () => void;
  /** `app.exit(code)`: leaves now, without asking the page again (the page asked for the restart, after saving). */
  exit: (code: number) => void;
}

/** Cleans up, schedules the new instance and leaves. A cleanup that throws never stops the restart. */
export function restartApp(steps: RestartSteps): void {
  for (const cleanup of steps.cleanups) {
    try {
      cleanup();
    } catch {
      // best effort: the process is leaving anyway
    }
  }
  steps.relaunch();
  steps.exit(0);
}
