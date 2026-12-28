// Finds the external programs the exporter starts (ffmpeg, ffprobe). Mirrors Muninn.Core/Platforms/ToolLocator so the exporter uses the same
// binary as the server: 1. MUNINN_<NAME> when it points at a file; 2. the bundled folder MUNINN_BIN (the installers carry ffmpeg there);
// 3. MUNINN_TOOLS (or PHOTOSTORY_TOOLS, default the `tools` folder of the app data, see defaultToolsRoot): bin/<name>, then <name>; 4. PATH. `.exe` is added on Windows.
// When nothing is found the bare name comes back, so starting the process fails with the error it always had.
import { statSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';

export interface ToolEnv {
  platform: NodeJS.Platform;
  env: Record<string, string | undefined>;
  home: string;
  isFile: (file: string) => boolean;
}

/** The variable that overrides a tool: `whisper-cli` gives `MUNINN_WHISPER_CLI`. */
export function toolEnvName(tool: string): string {
  return 'MUNINN_' + tool.replace(/[^A-Za-z0-9]/g, '_').toUpperCase();
}

/** `<data>/tools` like PlatformPaths.ToolsRoot: Linux `$XDG_DATA_HOME/muninn`, Windows `%LOCALAPPDATA%\\Muninn`, macOS `~/Library/Application Support/Muninn`. */
export function defaultToolsRoot(e: ToolEnv): string {
  const nonEmpty = (v: string | undefined): string | undefined => (v && v.trim() ? v : undefined);
  if (e.platform === 'win32') {
    return path.win32.join(nonEmpty(e.env.LOCALAPPDATA) ?? path.win32.join(e.home, 'AppData', 'Local'), 'Muninn', 'tools');
  }
  if (e.platform === 'darwin') {
    return path.posix.join(e.home, 'Library', 'Application Support', 'Muninn', 'tools');
  }
  return path.posix.join(nonEmpty(e.env.XDG_DATA_HOME) ?? path.posix.join(e.home, '.local', 'share'), 'muninn', 'tools');
}

/** Full path of the tool, or null when it is in none of the places above. */
export function locateTool(name: string, e: ToolEnv): string | null {
  const p = e.platform === 'win32' ? path.win32 : path.posix;
  const value = (key: string): string | undefined => {
    const v = e.env[key];
    return v && v.trim() ? v : undefined;
  };
  const file = e.platform === 'win32' && !name.toLowerCase().endsWith('.exe') ? `${name}.exe` : name;
  const candidate = (dir: string): string | null => {
    const full = p.join(dir, file);
    return e.isFile(full) ? full : null;
  };
  const explicit = value(toolEnvName(name));
  if (explicit && e.isFile(explicit)) {
    return explicit;
  }
  const bin = value('MUNINN_BIN');
  const bundled = bin ? candidate(bin) : null;
  if (bundled) {
    return bundled;
  }
  const root = value('MUNINN_TOOLS') ?? value('PHOTOSTORY_TOOLS') ?? defaultToolsRoot(e);
  const inTools = candidate(p.join(root, 'bin')) ?? candidate(root);
  if (inTools) {
    return inTools;
  }
  const searchPath = value('PATH') ?? (e.platform === 'win32' ? value('Path') : undefined) ?? '';
  for (const dir of searchPath.split(e.platform === 'win32' ? ';' : ':')) {
    if (!dir) {
      continue;
    }
    const onPath = candidate(dir);
    if (onPath) {
      return onPath;
    }
  }
  return null;
}

function isFile(file: string): boolean {
  try {
    return statSync(file).isFile();
  } catch {
    return false;
  }
}

const hits = new Map<string, string>();

/** The program to start for `name` in this process (real environment and file system); only hits are remembered. */
export function resolveTool(name: string): string {
  if (name.includes('/') || name.includes('\\')) {
    return name;
  }
  const known = hits.get(name);
  if (known) {
    return known;
  }
  const found = locateTool(name, { platform: process.platform, env: process.env, home: os.homedir(), isFile });
  if (found) {
    hits.set(name, found);
  }
  return found ?? name;
}

/**
 * What goes before every file ffmpeg reads: the limits of the agent server (Muninn.Core/Processing/LocalInputs), nothing in the app. A name that ffmpeg
 * would take for a series of pictures (`x%d.tif`) loses the only format that reads names this way.
 */
export function inputOptions(file: string, env: Record<string, string | undefined> = process.env): string[] {
  const options = (env.MUNINN_INPUT_OPTIONS ?? '').split(' ').filter(Boolean);
  return /%(\d*d|[*?[{%])/.test(file) ? options.map((o) => o.split(',').filter((f) => f !== 'image2').join(',')) : options;
}
