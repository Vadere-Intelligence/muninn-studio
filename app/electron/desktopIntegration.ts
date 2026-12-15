// Linux AppImage: the launcher (.desktop) and the icon that put Muninn in the applications menu and the search of the desktop.
// An AppImage does not integrate itself: on the first start Muninn offers to write them under ~/.local/share, and keeps the path
// right when the AppImage is moved. Free of Electron imports so the unit tests can load it (like platformPaths.ts).
import path from 'node:path';
import { en, es } from '../src/locales';

/** Base name of the launcher: the same as `desktopName` in package.json, so the window's app id (Wayland) and WM_CLASS (X11) match it. */
export const DESKTOP_ID = 'muninn';
/** The sizes the launcher installs, so the desktop never shrinks the big one: the same as LINUX_SIZES in scripts/make-icons.mjs. */
export const ICON_SIZES = [16, 22, 24, 32, 48, 64, 96, 128, 192, 256, 512] as const;
/** Key of our own launcher that records which AppImage it opens: a launcher without it was not written by Muninn and is never touched. */
export const APPIMAGE_KEY = 'X-Muninn-AppImage';
/** Type of the `.muninn` project file (the same as `fileAssociations` in electron-builder.config.cjs): a double click opens it in Muninn. */
export const PROJECT_MIME = 'application/x-muninn-project';

export interface DesktopPaths {
  /** `<data>/applications/muninn.desktop` */
  desktopFile: string;
  /** `<data>/icons/hicolor`, the icon theme every desktop falls back to. */
  iconTheme: string;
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
    iconTheme: path.posix.join(data, 'icons', 'hicolor'),
    mimeFile: path.posix.join(data, 'mime', 'packages', `${DESKTOP_ID}.xml`),
    mimeDir: path.posix.join(data, 'mime'),
  };
}

/** `<data>/icons/hicolor/<n>x<n>/apps/muninn.png` */
export function iconFile(paths: DesktopPaths, size: number): string {
  return path.posix.join(paths.iconTheme, `${size}x${size}`, 'apps', `${DESKTOP_ID}.png`);
}

/**
 * One argument of an `Exec=` line: quoted, with `"`, `` ` ``, `$` and `\` escaped inside the quotes (Desktop Entry spec, «The Exec key»),
 * then every `\` doubled again because the value is a string of the .desktop file, and every `%` doubled (a lone `%` starts a field code).
 * A path with a line break cannot be written (it would add a line to the file): it throws.
 */
export function execArg(arg: string): string {
  if (/[\r\n]/.test(arg)) {
    throw new Error('exec-line-break');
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
  // an empty file is what a full disk left of ours up to 1.1.0, not someone else's launcher
  if (existing === null || existing.trim() === '') {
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
  readBytes(file: string): Uint8Array | null;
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

/** One size of the app's icon, as a PNG. */
export interface LauncherIcon {
  size: number;
  png: Uint8Array;
}

/**
 * `launcherState` of what is on disk, counting the icons too: our launcher for this AppImage with an old or missing icon is «moved», so the
 * start writes it again. Up to 1.1.0 the icon was the «M» from before the brand; an AppImage replaced under the same name left it there.
 */
export function installedState(fs: LauncherFs, paths: DesktopPaths, appImage: string, icons: LauncherIcon[]): LauncherState {
  const state = launcherState(fs.readText(paths.desktopFile), appImage);
  if (state !== 'current') {
    return state;
  }
  const same = icons.every(({ size, png }) => {
    const found = fs.readBytes(iconFile(paths, size));
    return found !== null && Buffer.compare(found, png) === 0;
  });
  return same ? 'current' : 'moved';
}

/** Writes the icons, the type of the project file and the launcher, in that order: desktops look for the icon when the launcher changes. */
export function writeLauncher(fs: LauncherFs, paths: DesktopPaths, appImage: string, icons: LauncherIcon[]): void {
  const entry = desktopEntry(appImage);
  for (const { size, png } of icons) {
    fs.write(iconFile(paths, size), png);
  }
  fs.write(paths.mimeFile, projectMimeXml());
  fs.write(paths.desktopFile, entry, 0o755);
}

/** Removes the launcher and the icons, only when the launcher is ours. True when something was removed. */
export function removeLauncher(fs: LauncherFs, paths: DesktopPaths): boolean {
  const existing = fs.readText(paths.desktopFile);
  if (existing === null || launcherTarget(existing) === null) {
    return false;
  }
  fs.remove(paths.desktopFile);
  for (const size of ICON_SIZES) {
    fs.remove(iconFile(paths, size));
  }
  fs.remove(paths.mimeFile);
  return true;
}

/**
 * The programs that make the desktop read again what was written or removed. `gtk-update-icon-cache` only when the user's icon theme has a
 * cache: GTK would keep answering with it, and creating one where there is none would hide the icons other programs add later.
 */
export function refreshCommands(paths: DesktopPaths, hasIconCache: boolean): [tool: string, args: string[]][] {
  return [
    ['update-mime-database', [paths.mimeDir]],
    ['update-desktop-database', [path.posix.dirname(paths.desktopFile)]],
    ...(hasIconCache ? [['gtk-update-icon-cache', ['-q', '-t', '-f', paths.iconTheme]] as [string, string[]]] : []),
  ];
}
