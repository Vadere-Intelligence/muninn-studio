// Which window system Muninn uses on Linux: native Wayland or X11 (XWayland inside a Wayland session). Pure logic, free of Electron imports so the
// unit tests can load it; ozoneStart.ts acts on it.
//
// Electron 41 settles the platform before it runs any JavaScript: `wayland` when XDG_SESSION_TYPE is exactly «wayland», `x11` otherwise. WAYLAND_DISPLAY
// is not looked at, `--ozone-platform-hint` and ELECTRON_OZONE_PLATFORM_HINT are no longer read, and a switch appended from JavaScript comes too late.
// So the only way to change it is to start again with `--ozone-platform` on the command line.
import path from 'node:path';

export type OzonePlatform = 'wayland' | 'x11';
export type OzoneMode = OzonePlatform | 'auto';
type Env = Record<string, string | undefined>;

/** Set on the process Muninn starts again, so it never does it twice: what that process is (`fallback` = X11 because Wayland did not start). */
export const STAGE_VARIABLE = 'MUNINN_OZONE_STAGE';

export interface OzoneDecision {
  /** The platform to start again with, or null to go on as we are. */
  restartWith: OzonePlatform | null;
  /** Watch this start and open through X11 if Wayland does not come up. */
  guard: boolean;
  reason: 'not-linux' | 'already-restarted' | 'command-line' | 'automation' | 'no-display' | 'as-wanted' | 'other-platform';
}

export interface OzoneInput {
  platform: NodeJS.Platform;
  argv: readonly string[];
  env: Env;
  /** Whether there is a Wayland socket at this path. */
  isSocket: (file: string) => boolean;
}

/** The value of a switch (the last one wins, as in Chromium), '' when it has none, or null when it is not there. Nothing after `--` is a switch. */
export function switchValue(argv: readonly string[], name: string): string | null {
  let found: string | null = null;
  for (const arg of argv.slice(1)) {
    if (arg === '--') {
      break;
    }
    if (arg === `--${name}`) {
      found = '';
    } else if (arg.startsWith(`--${name}=`)) {
      found = arg.slice(name.length + 3);
    }
  }
  return found;
}

export function ozoneMode(value: string | null | undefined): OzoneMode | null {
  const v = (value ?? '').trim().toLowerCase();
  return v === 'wayland' || v === 'x11' || v === 'auto' ? v : null;
}

/** The socket of the compositor, found as libwayland does (WAYLAND_DISPLAY, or `wayland-0` in a Wayland session), or null when there is none. */
export function waylandSocket(env: Env, isSocket: (file: string) => boolean): string | null {
  const name = env.WAYLAND_DISPLAY || (env.XDG_SESSION_TYPE === 'wayland' ? 'wayland-0' : '');
  if (!name) {
    return null;
  }
  if (!path.posix.isAbsolute(name) && !env.XDG_RUNTIME_DIR) {
    return null;
  }
  const file = path.posix.isAbsolute(name) ? name : path.posix.join(env.XDG_RUNTIME_DIR!, name);
  return isSocket(file) ? file : null;
}

export function decideOzone({ platform, argv, env, isSocket }: OzoneInput): OzoneDecision {
  const keep = (reason: OzoneDecision['reason'], guard = false): OzoneDecision => ({ restartWith: null, guard, reason });
  if (platform !== 'linux') {
    return keep('not-linux');
  }
  const x11 = Boolean(env.DISPLAY);
  if (env[STAGE_VARIABLE]) {
    return keep('already-restarted', env[STAGE_VARIABLE] === 'wayland' && x11);
  }
  if (switchValue(argv, 'ozone-platform') !== null) {
    return keep('command-line');
  }
  // Playwright and debuggers are attached to this very process: starting again would leave them talking to nobody.
  if (argv.some((a) => /^--(inspect|remote-debugging-)/.test(a))) {
    return keep('automation');
  }
  // --ozone-platform-hint does nothing in Electron 41 by itself: what it asks for is done here.
  const mode = ozoneMode(switchValue(argv, 'ozone-platform-hint')) ?? ozoneMode(env.MUNINN_OZONE) ?? 'auto';
  const wayland = env.WAYLAND_SOCKET !== undefined || waylandSocket(env, isSocket) !== null;
  if (!wayland && !x11) {
    return keep('no-display');
  }
  // Asked for or not, a system that is not there is never used: Electron crashes on it.
  const want: OzonePlatform = !wayland ? 'x11' : !x11 ? 'wayland' : mode === 'x11' ? 'x11' : 'wayland';
  const chosenByElectron: OzonePlatform = env.XDG_SESSION_TYPE === 'wayland' ? 'wayland' : 'x11';
  if (want === chosenByElectron) {
    return keep('as-wanted', want === 'wayland' && x11);
  }
  return { ...keep('other-platform'), restartWith: want };
}

/** The same arguments with another `--ozone-platform`, placed first so that it is a switch even when the command line has a `--`. */
export function withPlatform(args: readonly string[], platform: OzonePlatform): string[] {
  const end = args.indexOf('--');
  const isOurs = (a: string, i: number): boolean => (end < 0 || i < end) && a.startsWith('--ozone-platform=');
  return [`--ozone-platform=${platform}`, ...args.filter((a, i) => !isOurs(a, i))];
}

/** A `--enable-features` list with one more feature, unless it is there or the person disabled it. Null when there is nothing to change. */
export function withFeature(enabled: string, disabled: string, feature: string): string | null {
  const list = (s: string): string[] => s.split(',').map((f) => f.trim()).filter(Boolean);
  if ([...list(enabled), ...list(disabled)].some((f) => f.split(/[<:]/)[0] === feature)) {
    return null;
  }
  return [...list(enabled), feature].join(',');
}

/** What to run to open Muninn again from outside this process: the AppImage when we run from one (its mounted files go away with us). */
export function startCommand(env: Env, execPath: string): string {
  const { APPIMAGE: image, APPDIR: mounted } = env;
  return image && mounted && path.posix.isAbsolute(image) && execPath.startsWith(mounted.replace(/\/*$/, '/')) ? image : execPath;
}
