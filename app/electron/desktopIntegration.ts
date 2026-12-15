// Linux AppImage: the launcher (.desktop) and the icon that put Muninn in the applications menu and the search of the desktop.
// An AppImage does not integrate itself: on the first start Muninn offers to write them under ~/.local/share, and keeps the path
// right when the AppImage is moved. Free of Electron imports so the unit tests can load it (like platformPaths.ts).
import path from 'node:path';
import { en, es } from '../src/locales';

/** Base name of the launcher: the same as `desktopName` in package.json, so the window's app id (Wayland) and WM_CLASS (X11) match it. */
export const DESKTOP_ID = 'muninn';
/** The size of the icon we have (build/icon.png). */
export const ICON_SIZE = 512;
/** Key of our own launcher that records which AppImage it opens: a launcher without it was not written by Muninn and is never touched. */
export const APPIMAGE_KEY = 'X-Muninn-AppImage';
/** Type of the `.muninn` project file (the same as `fileAssociations` in electron-builder.config.cjs): a double click opens it in Muninn. */
export const PROJECT_MIME = 'application/x-muninn-project';

export interface DesktopPaths {
  /** `<data>/applications/muninn.desktop` */
  desktopFile: string;
  /** `<data>/icons/hicolor/512x512/apps/muninn.png` */
  iconFile: string;
  /** `<data>/mime/packages/muninn.xml`: tells the desktop that `*.muninn` files are Muninn projects. */
  mimeFile: string;
  /** `<data>/mime`, the folder `update-mime-database` rebuilds after the file is written or removed. */
  mimeDir: string;
}

/** Where the launcher and the icon go: `$XDG_DATA_HOME` (default `~/.local/share`), as the freedesktop specs say. */
export function desktopPaths(env: Record<string, string | undefined>, home: string): DesktopPaths {
  const data = env.XDG_DATA_HOME && path.posix.isAbsolute(env.XDG_DATA_HOME) ? env.XDG_DATA_HOME : path.posix.join(home, '.local', 'share');
  return {
    desktopFile: path.posix.join(data, 'applications', `${DESKTOP_ID}.desktop`),
    iconFile: path.posix.join(data, 'icons', 'hicolor', `${ICON_SIZE}x${ICON_SIZE}`, 'apps', `${DESKTOP_ID}.png`),
    mimeFile: path.posix.join(data, 'mime', 'packages', `${DESKTOP_ID}.xml`),
    mimeDir: path.posix.join(data, 'mime'),
  };
}

/**
 * One argument of an `Exec=` line: quoted, with `"`, `` ` ``, `$` and `\` escaped inside the quotes (Desktop Entry spec, «The Exec key»),
 * then every `\` doubled again because the value is a string of the .desktop file, and every `%` doubled (a lone `%` starts a field code).
 * A path with a line break cannot be written (it would add a line to the file): it throws.
 */
export function execArg(arg: string): string {
  if (/[\r\n]/.test(arg)) {
    throw new Error('A path with a line break cannot go in a launcher');
  }
  const quoted = `"${arg.replace(/(["`$\\])/g, '\\$1')}"`;
  return quoted.replace(/\\/g, '\\\\').replace(/%/g, '%%');
}

/** A string value of the .desktop file: no line breaks (they would end the entry). */
function value(text: string): string {
  return text.replace(/\\/g, '\\\\').replace(/\r?\n/g, ' ');
}

/** The launcher for the AppImage at `appImage`. Categories and comments as in electron-builder.config.cjs. */
export function desktopEntry(appImage: string): string {
  return [
    '[Desktop Entry]',
    'Type=Application',
    'Name=Muninn',
    `GenericName=${value(en['main.launcher.genericName'])}`,
    `GenericName[es]=${value(es['main.launcher.genericName'])}`,
    `Comment=${value(en['main.launcher.comment'])}`,
    `Comment[es]=${value(es['main.launcher.comment'])}`,
    // what people type in the search of the desktop (Pedro typed «munnin»)
    `Keywords=${value(en['main.launcher.keywords'])}`,
    `Keywords[es]=${value(es['main.launcher.keywords'])}`,
    // %F: the desktop passes local paths (with %U, GNOME, Thunar and Nemo pass file:// URLs)
    `Exec=${execArg(appImage)} %F`,
    `Icon=${DESKTOP_ID}`,
    'Terminal=false',
    'Categories=AudioVideo;',
    `StartupWMClass=${DESKTOP_ID}`,
    `MimeType=${PROJECT_MIME};`,
    `${APPIMAGE_KEY}=${value(appImage)}`,
    '',
  ].join('\n');
}

/** The AppImage a launcher of ours opens, or null when the launcher is not ours. */
export function launcherTarget(content: string): string | null {
  for (const line of content.split(/\r?\n/)) {
    if (line.startsWith(`${APPIMAGE_KEY}=`)) {
      return line.slice(APPIMAGE_KEY.length + 1).replace(/\\\\/g, '\\');
    }
  }
  return null;
}

/** What is on disk: no launcher, ours for this AppImage, ours for an AppImage that has moved (or a newer one), or someone else's. */
export type LauncherState = 'missing' | 'current' | 'moved' | 'foreign';

export function launcherState(existing: string | null, appImage: string): LauncherState {
  if (existing === null) {
    return 'missing';
  }
  const target = launcherTarget(existing);
  if (target === null) {
    return 'foreign';
  }
  if (target !== appImage) {
    return 'moved';
  }
  try {
    return existing === desktopEntry(appImage) ? 'current' : 'moved';
  } catch {
    // a path that cannot go in a launcher: writing it fails and says so
    return 'moved';
  }
}

/** The answer saved in the config: yes (keep the launcher), no (never ask again), or not asked yet. */
export type IntegrationChoice = 'yes' | 'no' | undefined;

/** What to do on start: ask, write the launcher without asking (it is ours and out of date, or was removed while the answer is yes), or nothing. */
export function startAction(choice: IntegrationChoice, state: LauncherState): 'ask' | 'write' | 'nothing' {
  if (state === 'foreign') {
    return 'nothing';
  }
  if (choice === 'no') {
    return 'nothing';
  }
  if (choice === 'yes') {
    return state === 'current' ? 'nothing' : 'write';
  }
  // Not asked yet: a launcher of ours already there (written by an earlier install) is kept up to date instead of asking.
  if (state === 'current') {
    return 'nothing';
  }
  return state === 'moved' ? 'write' : 'ask';
}

/** What the switch of Settings does: write or remove our launcher; never anything to a launcher Muninn did not write (R1-17). */
export function settingsAction(on: boolean, state: LauncherState): 'write' | 'remove' | 'nothing' {
  if (state === 'foreign') {
    return 'nothing';
  }
  return on ? 'write' : 'remove';
}

/** The AppImage this process runs from, when it is one on Linux (the AppImage runtime sets APPIMAGE to its absolute path). */
export function runningAppImage(platform: NodeJS.Platform, env: Record<string, string | undefined>): string | null {
  const p = env.APPIMAGE;
  return platform === 'linux' && p && path.posix.isAbsolute(p) ? p : null;
}

/** The file operations, injectable for the tests (node:fs in the app). */
export interface LauncherFs {
  readText(file: string): string | null;
  write(file: string, data: string | Uint8Array, mode?: number): void;
  remove(file: string): void;
}

/** The shared-mime-info description of the project file (freedesktop «Shared MIME-info Database»). */
export function projectMimeXml(): string {
  return [
    '<?xml version="1.0" encoding="UTF-8"?>',
    '<mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">',
    `  <mime-type type="${PROJECT_MIME}">`,
    `    <comment>${en['main.filter.project']}</comment>`,
    `    <comment xml:lang="es">${es['main.filter.project']}</comment>`,
    '    <sub-class-of type="application/zip"/>',
    '    <glob pattern="*.muninn"/>',
    '  </mime-type>',
    '</mime-info>',
    '',
  ].join('\n');
}

/** Writes the launcher, the icon and the type of the project file (the caller then runs `update-mime-database`). */
export function writeLauncher(fs: LauncherFs, paths: DesktopPaths, appImage: string, icon: Uint8Array): void {
  fs.write(paths.iconFile, icon);
  fs.write(paths.mimeFile, projectMimeXml());
  fs.write(paths.desktopFile, desktopEntry(appImage), 0o755);
}

/** Removes the launcher and the icon, only when the launcher is ours. True when something was removed. */
export function removeLauncher(fs: LauncherFs, paths: DesktopPaths): boolean {
  const existing = fs.readText(paths.desktopFile);
  if (existing === null || launcherTarget(existing) === null) {
    return false;
  }
  fs.remove(paths.desktopFile);
  fs.remove(paths.iconFile);
  fs.remove(paths.mimeFile);
  return true;
}
