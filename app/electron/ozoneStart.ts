// Puts the decision of ozone.ts into practice. Called by entry.ts before anything of the app is loaded (no window, no lock, no engine yet).
import { app } from 'electron';
import { spawn } from 'node:child_process';
import { statSync } from 'node:fs';
import { decideOzone, STAGE_VARIABLE, startCommand, withFeature, withPlatform } from './ozone';

function isSocket(file: string): boolean {
  try {
    return statSync(file).isSocket();
  } catch {
    return false;
  }
}

/** A GPU process that cannot work on Wayland takes Electron down in the first moments, with the window already there. */
const SETTLE_MS = 3000;

/**
 * Electron dies at once when the compositor refuses it, before any event we could catch. A small shell waits on a pipe that only this process holds:
 * if we go away before the window has been up for a moment, the pipe closes and the shell opens Muninn again through X11. After that (or on a normal
 * exit) it is told to go. The X11 start is marked, so it can never come back here.
 */
function watchStart(): void {
  const command = startCommand(process.env, process.execPath);
  const script = 'read -r _ || { echo "[muninn] Wayland did not start: opening through X11" >&2; exec "$@"; }';
  const watcher = spawn('/bin/sh', ['-c', script, 'muninn', command, ...withPlatform(process.argv.slice(1), 'x11')], {
    detached: true,
    stdio: ['pipe', 'inherit', 'inherit'],
    env: { ...process.env, [STAGE_VARIABLE]: 'fallback' },
  });
  let waiting = true;
  const started = (): void => {
    if (waiting) {
      waiting = false;
      watcher.kill();
    }
  };
  // no shell: Muninn just starts without this safety net
  watcher.on('error', () => undefined);
  watcher.stdin?.on('error', () => undefined);
  watcher.unref();
  app.on('browser-window-created', (_event, win) => win.once('show', () => setTimeout(started, SETTLE_MS).unref()));
  process.on('exit', started);
}

/** Chooses Wayland or X11. Does not return when Muninn has to start again: the new program takes the place of this process (same PID, same terminal). */
export function startOnRightPlatform(): void {
  const decision = decideOzone({ platform: process.platform, argv: process.argv, env: process.env, isSocket });
  if (decision.restartWith && typeof process.execve === 'function') {
    process.execve(process.execPath, [process.argv0, ...withPlatform(process.argv.slice(1), decision.restartWith)], {
      ...process.env,
      [STAGE_VARIABLE]: decision.restartWith,
    } as NodeJS.ProcessEnv);
  }
  // Only for this process: the engine, the exporter and a later restart must not inherit it.
  delete process.env[STAGE_VARIABLE];
  if (decision.guard) {
    watchStart();
  }
  if (process.platform === 'linux' && app.commandLine.getSwitchValue('ozone-platform') === 'wayland') {
    // Title bar and borders where the compositor draws none (GNOME). On by default in Electron 41; asked for so that it does not depend on it.
    const features = withFeature(app.commandLine.getSwitchValue('enable-features'), app.commandLine.getSwitchValue('disable-features'), 'WaylandWindowDecorations');
    if (features) {
      app.commandLine.appendSwitch('enable-features', features);
    }
  }
}
