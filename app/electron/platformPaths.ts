// Per-OS folders and bundled-binary location. Mirrors Muninn.Core/Platforms (PlatformPaths, ToolLocator). Free of Electron imports so the unit tests can load it.
import path from 'node:path';

export interface PlatformEnv {
  platform: NodeJS.Platform;
  arch: string;
  env: Record<string, string | undefined>;
  home: string;
}

const nonEmpty = (value: string | undefined): string | undefined => (value ? value : undefined);

/** Root of the caches: Linux `$XDG_CACHE_HOME/muninn` (default `~/.cache/muninn`), Windows `%LOCALAPPDATA%\Muninn`, macOS `~/Library/Caches/Muninn`. */
export function cacheRoot(p: PlatformEnv): string {
  if (p.platform === 'win32') {
    return path.win32.join(nonEmpty(p.env.LOCALAPPDATA) ?? path.win32.join(p.home, 'AppData', 'Local'), 'Muninn');
  }
  if (p.platform === 'darwin') {
    return path.posix.join(p.home, 'Library', 'Caches', 'Muninn');
  }
  return path.posix.join(nonEmpty(p.env.XDG_CACHE_HOME) ?? path.posix.join(p.home, '.cache'), 'muninn');
}

/** Root of the persistent data: Linux `$XDG_DATA_HOME/muninn`, Windows `%APPDATA%\Muninn`, macOS `~/Library/Application Support/Muninn`. */
export function dataRoot(p: PlatformEnv): string {
  if (p.platform === 'win32') {
    return path.win32.join(nonEmpty(p.env.APPDATA) ?? path.win32.join(p.home, 'AppData', 'Roaming'), 'Muninn');
  }
  if (p.platform === 'darwin') {
    return path.posix.join(p.home, 'Library', 'Application Support', 'Muninn');
  }
  return path.posix.join(nonEmpty(p.env.XDG_DATA_HOME) ?? path.posix.join(p.home, '.local', 'share'), 'muninn');
}

/** The app cache of the server (`MUNINN_APP_CACHE` wins). */
export function appCacheDir(p: PlatformEnv): string {
  return nonEmpty(p.env.MUNINN_APP_CACHE) ?? joinFor(p.platform, cacheRoot(p), 'app');
}

export function shadersDir(p: PlatformEnv): string {
  return nonEmpty(p.env.MUNINN_SHADERS) ?? joinFor(p.platform, dataRoot(p), 'shaders');
}

/** Executable suffix of the platform (`.exe` on Windows). */
export function exeSuffix(platform: NodeJS.Platform): string {
  return platform === 'win32' ? '.exe' : '';
}

/** Folder name of the bundled binaries: `linux-x64`, `win-x64`, `mac-arm64` (same names as `bin/${os}-${arch}` in electron-builder). */
export function binFolderName(platform: NodeJS.Platform, arch: string): string {
  const os = platform === 'win32' ? 'win' : platform === 'darwin' ? 'mac' : 'linux';
  return `${os}-${arch}`;
}

/** `<resources>/bin/<os>-<arch>`: where the packaged app carries ffmpeg, tsMuxeR... passed to the server as `MUNINN_BIN`. */
export function bundledBinDir(resources: string, platform: NodeJS.Platform, arch: string): string {
  return joinFor(platform, resources, 'bin', binFolderName(platform, arch));
}

/** The packaged .NET server executable. */
export function serverExecutable(resources: string, platform: NodeJS.Platform): string {
  return joinFor(platform, resources, 'server', 'muninn-server' + exeSuffix(platform));
}

/** The path of a muninn-file:// URL as a file path: on Windows `/C:/x/y` is `C:\x\y`. */
export function pathFromUrlPathname(pathname: string, platform: NodeJS.Platform): string {
  if (platform === 'win32' && /^\/[A-Za-z]:/.test(pathname)) {
    return pathname.slice(1);
  }
  return pathname;
}

function joinFor(platform: NodeJS.Platform, ...parts: string[]): string {
  return (platform === 'win32' ? path.win32 : path.posix).join(...parts);
}
