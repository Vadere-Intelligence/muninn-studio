import { app, BrowserWindow, dialog, ipcMain, Menu, powerSaveBlocker, protocol, screen, shell, session, type MenuItemConstructorOptions } from 'electron';
import { spawn, spawnSync } from 'node:child_process';
import { chmodSync, createReadStream, existsSync, mkdirSync, readFileSync, promises as fs, renameSync, rmSync, utimesSync, writeFileSync } from 'node:fs';
import { Readable } from 'node:stream';
import os from 'node:os';
import path from 'node:path';
import { RPC_METHODS, type AppInfo, type CloseReply, type DesktopIntegrationStatus, type GraphicsInfo, type LibraryDownloadResult, type LibraryDownloadState, type ModelsDownloadResult, type ModelsSnapshot, type PathInfo, type RecentProject } from '../shared/api';
import { closeQuestion, FlushWait } from './closing';
import { PendingOpen, projectFromArgs } from './openFiles';
import { ModelDownloadManager, packStates } from './modelDownloader';
import { LibraryDownloadManager } from './libraryInstaller';
import { LIBRARY_PACKAGE, libraryDownloadable } from '../shared/library';
import { inOrder, stillThere, writeJson } from './files';
import { registerModelRemoval } from './modelRemoval';
import { startCommand } from './ozone';
import { restartApp } from './restart';
import { graphicsLogLine, readGraphics, WEBGL_RENDERER_SCRIPT, windowSystem } from './graphics';
import { freePaths } from './freePaths';
import { cacheFileFor, OutputGuard, trustedQueueOutputs } from './guards';
import { RpcClient, type RpcError } from './rpcClient';
import { languageState, setMainLocale, tm, type LanguageState } from './language';
import { desktopPaths, ICON_SIZES, installedState, launcherState, refreshCommands, removeLauncher, runningAppImage, settingsAction, startAction, writeLauncher, type IntegrationChoice, type LauncherFs, type LauncherIcon } from './desktopIntegration';
import type { LanguagePref } from '../shared/i18n';
import { appCacheDir, shadersDir as defaultShadersDir, type PlatformEnv } from './platformPaths';
import { CANCELLED_CODE, cancelledReply, packRpcError, type RpcErrorData } from '../shared/rpcError';
import { safeFileName } from '../shared/fileName';
import { isStoreName, readStore, writeStore } from './jsonStore';
import { isPowerAction, requestPower, type PowerCommand } from './power';
import { fetchTileBytes } from '../../renderer/src/map/tileFetch';

const repoRoot = path.resolve(__dirname, '..', '..');
// The luma masks the server extracts live in the cache folder, which the UI may read; imported masks are served from the shaders folder.
const platformEnv: PlatformEnv = { platform: process.platform, arch: process.arch, env: process.env, home: os.homedir() };
const cacheDir = appCacheDir(platformEnv);
process.env.MUNINN_LUMAS ??= path.join(cacheDir, 'lumas');
const shadersDir = defaultShadersDir(platformEnv);
const devUrl = process.env.VITE_DEV_SERVER_URL;

if (process.env.MUNINN_USER_DATA) {
  app.setPath('userData', process.env.MUNINN_USER_DATA);
}

if (process.platform === 'linux') {
  // Wayland or X11 is settled before this file runs (ozoneStart.ts): a switch set here would come too late.
  // The window's WM_CLASS (X11) as the launcher's StartupWMClass, so the dock and the search group the window with «Muninn»
  // (Wayland's app id comes from `desktopName` in package.json).
  app.commandLine.appendSwitch('class', 'muninn');
}
// ANGLE's OpenGL backend only on Linux (MUNINN_ANGLE overrides it everywhere): Windows keeps D3D11 and macOS Metal, which also work without a vendor OpenGL driver.
const angle = process.env.MUNINN_ANGLE ?? (process.platform === 'linux' ? 'gl' : 'default');
if (angle !== 'default') {
  app.commandLine.appendSwitch('use-angle', angle);
}
app.commandLine.appendSwitch('ignore-gpu-blocklist');
app.commandLine.appendSwitch('autoplay-policy', 'no-user-gesture-required');
// A page whose WebGL context was lost (a driver reset, a GPU under pressure) may create a new one: Chromium otherwise blocks 3D for the
// whole app after a couple of losses, and the preview stays black until Muninn is started again. Must be called before the app is ready.
app.disableDomainBlockingFor3DAPIs();

// Files the UI may load (proxies, thumbnails, mixed audio) live in the cache folder and are served through muninn-file://.
protocol.registerSchemesAsPrivileged([{ scheme: 'muninn-file', privileges: { standard: true, secure: true, supportFetchAPI: true, stream: true, corsEnabled: true } }]);

const RAW_EXTENSIONS = ['.cr2', '.cr3', '.crw', '.nef', '.nrw', '.arw', '.sr2', '.srf', '.dng', '.orf', '.rw2', '.raf', '.pef', '.srw', '.3fr', '.erf', '.kdc', '.mrw', '.raw', '.x3f'];
const PHOTO_EXTENSIONS = new Set(['.jpg', '.jpeg', '.png', '.heic', '.heif', '.webp', '.tif', '.tiff', '.bmp', '.avif', '.gif', ...RAW_EXTENSIONS]);
const VIDEO_EXTENSIONS = new Set(['.mp4', '.mov', '.m4v', '.mkv', '.webm', '.avi', '.mts', '.m2ts']);
const AUDIO_EXTENSIONS = new Set(['.mp3', '.flac', '.wav', '.ogg', '.m4a', '.aac', '.opus', '.wma']);
let mainWindow: BrowserWindow | null = null;
let rpc: RpcClient | null = null;
/** Where the UI may make the server write (see OutputGuard). The app's own cache always (e.g. the poster of the final screen). */
const outputs = new OutputGuard();
outputs.allowFolder(cacheDir);
/** A recording larger than this is refused (about 8 hours of voice in Opus). */
const MAX_RECORDING_BYTES = 500 * 1024 * 1024;
/** Hooks for the e2e battery and the review scripts (window.__muninn): never in the packaged app unless asked for. */
const debugHooks = !app.isPackaged || process.env.MUNINN_DEBUG_HOOKS === '1';

/** A project file the system asked to open (a double click on a `.muninn`), waiting for the page to take it. */
const pendingOpen = new PendingOpen();
// macOS hands the file over with an event (it can come before the app is ready); the other systems start the program with it as an argument.
app.on('open-file', (event, file) => {
  event.preventDefault();
  pendingOpen.request(file);
  mainWindow?.focus();
});
{
  // a relative path (`muninn Viaje.muninn` from a terminal) is taken from the folder Muninn was started in (R2-12)
  const fromArgs = projectFromArgs(process.argv, existsSync, process.cwd());
  if (fromArgs) {
    pendingOpen.request(fromArgs);
  }
}

// One Muninn at a time per profile: two would share the cache and the recent list, and could save over each other's project.
if (!app.requestSingleInstanceLock()) {
  app.quit();
} else {
  app.on('second-instance', (_event, argv, workingDirectory) => {
    // a project double-clicked while Muninn is open opens in this window
    const file = projectFromArgs(argv, existsSync, workingDirectory);
    if (file) {
      pendingOpen.request(file);
    }
    if (mainWindow) {
      if (mainWindow.isMinimized()) {
        mainWindow.restore();
      }
      mainWindow.focus();
    }
  });
}


/** Who needs the computer awake right now (an export, the queue); the blocker lives while this is not empty. */
const awakeReasons = new Set<string>();
let awakeBlocker: number | null = null;

function setAwake(reason: string, on: boolean): void {
  if (on) {
    awakeReasons.add(reason);
  } else {
    awakeReasons.delete(reason);
  }
  if (awakeReasons.size > 0 && awakeBlocker === null) {
    awakeBlocker = powerSaveBlocker.start('prevent-app-suspension');
  } else if (awakeReasons.size === 0 && awakeBlocker !== null) {
    powerSaveBlocker.stop(awakeBlocker);
    awakeBlocker = null;
  }
}

/** Places the user chose in a save or folder dialog, kept by the main process alone (the page cannot write this file). */
interface ChosenOutputs {
  files: string[];
  folders: string[];
}
/** Only the newest choices are kept: enough for every job a queue can hold. */
const MAX_CHOSEN = 400;

function chosenOutputsFile(): string {
  return path.join(app.getPath('userData'), 'outputs.json');
}

function readChosenOutputs(): ChosenOutputs {
  try {
    const raw = JSON.parse(readFileSync(chosenOutputsFile(), 'utf8')) as Partial<ChosenOutputs>;
    const strings = (v: unknown): string[] => (Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : []);
    return { files: strings(raw.files), folders: strings(raw.folders) };
  } catch {
    return { files: [], folders: [] };
  }
}

function rememberChosen(kind: keyof ChosenOutputs, place: string): void {
  try {
    const saved = readChosenOutputs();
    saved[kind] = [place, ...saved[kind].filter((p) => p !== place)].slice(0, MAX_CHOSEN);
    mkdirSync(path.dirname(chosenOutputsFile()), { recursive: true });
    const temp = `${chosenOutputsFile()}.${process.pid}.tmp`;
    writeFileSync(temp, JSON.stringify(saved));
    renameSync(temp, chosenOutputsFile());
  } catch {
    // not remembered: a job of the queue that writes there needs the place chosen again after a restart
  }
}

/**
 * The queue of a previous run lists where its jobs write (`allow`): the places the user chose then may be used again by «Reanudar». The page
 * writes the queue, so only the places the main process itself saw chosen in a dialog count.
 */
function allowQueuedOutputs(): void {
  for (const file of trustedQueueOutputs(readStore(app.getPath('userData'), 'queue'), readChosenOutputs())) {
    outputs.allowFile(file);
  }
}

function runPowerCommand(command: PowerCommand): Promise<void> {
  return new Promise((resolve, reject) => {
    const child = spawn(command.cmd, command.args, { stdio: 'ignore', windowsHide: true });
    child.once('error', reject);
    child.once('exit', (code) => (code === 0 ? resolve() : reject(new Error(`${command.cmd} exited with ${String(code)}`))));
  });
}

function detectHardwareEncoder(): 'auto' | null {
  // The server tests every encoder with a one-frame encode and falls back to the CPU on its own.
  return process.env.MUNINN_HW === 'none' ? null : 'auto';
}

function recentFile(): string {
  return path.join(app.getPath('userData'), 'recent.json');
}

/** The recent films whose file is still there (a disk that takes long to answer keeps its films in the list). */
async function readRecent(): Promise<RecentProject[]> {
  try {
    const list = JSON.parse(await fs.readFile(recentFile(), 'utf8')) as RecentProject[];
    const there = await Promise.all(list.map((r) => stillThere(r.path)));
    return list.filter((_, i) => there[i]);
  } catch {
    return [];
  }
}

/** Changes of the recent list, one after the other. */
const recentChanges = inOrder();

interface WindowBounds {
  x: number;
  y: number;
  width: number;
  height: number;
  maximized: boolean;
}

/** What the app remembers between sessions (window size and place, the folder with the AI models). */
interface AppConfig {
  window?: WindowBounds;
  modelsDir?: string;
  /** The language chosen in Settings: `auto` (the system's), `en` or `es`. */
  language?: LanguagePref;
  /** Linux AppImage: the answer to «add Muninn to the applications menu?» (asked once; Settings can change it). */
  desktopIntegration?: IntegrationChoice;
}

/** The language to use now: the saved choice (or MUNINN_LANG) resolved against the system's language. */
function currentLanguage(): LanguageState {
  const state = languageState(readConfig().language, app.getLocale());
  setMainLocale(state.locale);
  return state;
}

function configFile(): string {
  return path.join(app.getPath('userData'), 'config.json');
}

function readConfig(): AppConfig {
  try {
    return JSON.parse(readFileSync(configFile(), 'utf8')) as AppConfig;
  } catch {
    return {};
  }
}

function writeConfig(patch: Partial<AppConfig>): void {
  try {
    mkdirSync(path.dirname(configFile()), { recursive: true });
    writeFileSync(configFile(), JSON.stringify({ ...readConfig(), ...patch }, null, 2));
  } catch {
    // not saved: the app just starts with its defaults next time
  }
}

/** The app's icon in one size: build/icons/linux, copied to dist/icons by scripts/build.mjs (which fails if it is not there). */
function iconPng(size: (typeof ICON_SIZES)[number]): string {
  return path.join(__dirname, '..', 'dist', 'icons', `${size}x${size}.png`);
}

/** The window and dialog icon. */
function windowIcon(): string {
  return iconPng(512);
}

/** The icons the launcher installs. */
function launcherIcons(): LauncherIcon[] {
  return ICON_SIZES.map((size) => ({ size, png: readFileSync(iconPng(size)) }));
}

const launcherFs: LauncherFs = {
  readText: (file) => {
    try {
      return readFileSync(file, 'utf8');
    } catch {
      return null;
    }
  },
  readBytes: (file) => {
    try {
      return readFileSync(file);
    } catch {
      return null;
    }
  },
  write: (file, data, mode) => {
    // all or nothing: a launcher cut short would lose the line that says it is ours, and Muninn would never touch it again
    const tmp = `${file}.tmp`;
    mkdirSync(path.dirname(file), { recursive: true });
    try {
      writeFileSync(tmp, data);
      if (mode !== undefined) {
        chmodSync(tmp, mode);
      }
      renameSync(tmp, file);
    } catch (e) {
      rmSync(tmp, { force: true });
      throw e;
    }
  },
  remove: (file) => rmSync(file, { force: true }),
};

function launcherPaths(): ReturnType<typeof desktopPaths> {
  return desktopPaths(process.env, os.homedir());
}

/** The desktop reads the type of the project file (`*.muninn`), the launcher and its icons again; nothing happens when the tools are missing. */
function refreshDesktopDatabases(): void {
  const paths = launcherPaths();
  try {
    // the icon theme spec: programs look again when the date of the theme's folder changes
    const now = new Date();
    utimesSync(paths.iconTheme, now, now);
  } catch {
    // no such folder: no icon to refresh
  }
  for (const [tool, args] of refreshCommands(paths, existsSync(path.join(paths.iconTheme, 'icon-theme.cache')))) {
    try {
      spawn(tool, args, { stdio: 'ignore', detached: true }).on('error', () => undefined).unref();
    } catch {
      // not installed: the double click works after the next login
    }
  }
}

/** Writes the launcher and icon for the running AppImage. False (and nothing said) when it cannot. */
function installLauncher(appImage: string): boolean {
  try {
    writeLauncher(launcherFs, launcherPaths(), appImage, launcherIcons());
    refreshDesktopDatabases();
    return true;
  } catch {
    return false;
  }
}

/** What Settings shows: whether this is an AppImage at all, and whether the launcher of this AppImage is in the menu. */
function launcherStatus(): DesktopIntegrationStatus {
  const appImage = runningAppImage(process.platform, process.env);
  if (!appImage) {
    return { available: false, installed: false };
  }
  const state = launcherState(launcherFs.readText(launcherPaths().desktopFile), appImage);
  return { available: true, installed: state === 'current', foreign: state === 'foreign' };
}

/**
 * First start of an AppImage: offer to add Muninn to the applications menu and the search (an AppImage does not do it by itself).
 * The answer is kept; with «yes» a moved AppImage gets its launcher updated without asking again.
 */
async function offerDesktopIntegration(win: BrowserWindow): Promise<void> {
  const appImage = runningAppImage(process.platform, process.env);
  if (!appImage) {
    return;
  }
  const choice = readConfig().desktopIntegration;
  const action = startAction(choice, installedState(launcherFs, launcherPaths(), appImage, launcherIcons()));
  if (action === 'write') {
    installLauncher(appImage);
    return;
  }
  if (action !== 'ask' || win.isDestroyed()) {
    return;
  }
  const r = await dialog.showMessageBox(win, {
    type: 'question',
    title: 'Muninn',
    icon: windowIcon(),
    buttons: [tm('main.launcher.add'), tm('main.launcher.no')],
    defaultId: 0,
    cancelId: 1,
    message: tm('main.launcher.question'),
    detail: tm('main.launcher.detail'),
  });
  const yes = r.response === 0;
  writeConfig({ desktopIntegration: yes ? 'yes' : 'no' });
  if (yes && !installLauncher(appImage) && !win.isDestroyed()) {
    await dialog.showMessageBox(win, { type: 'warning', title: 'Muninn', icon: windowIcon(), message: tm('main.launcher.failed') });
  }
}

/** The smallest window the editor is laid out for, shrunk to the screen when the screen is smaller (a 1366 x 768 laptop at 125 %). */
function minimumWindowSize(): { width: number; height: number } {
  const area = screen.getPrimaryDisplay().workAreaSize;
  return { width: Math.min(1100, area.width), height: Math.min(640, area.height) };
}

/** The saved window place, only when it still lands on a screen that is connected (a removed monitor must not hide the window). */
function savedBounds(): WindowBounds | null {
  const w = readConfig().window;
  const min = minimumWindowSize();
  if (!w || ![w.x, w.y, w.width, w.height].every((n) => Number.isFinite(n)) || w.width < min.width || w.height < min.height) {
    return null;
  }
  const visible = screen.getAllDisplays().some((d) => {
    const a = d.workArea;
    return w.x + 80 < a.x + a.width && w.x + w.width - 80 > a.x && w.y + 40 < a.y + a.height && w.y + 40 > a.y - 1;
  });
  return visible ? w : null;
}

function writeRecent(list: RecentProject[]): Promise<void> {
  return writeJson(recentFile(), list.slice(0, 8));
}

/** A proposed file name for a film title; an empty title proposes «My film» in the app's language. */
function fileNameFor(title: string): string {
  return safeFileName(title, tm('misc.app.defaultFilmName'));
}

/** Remembers a path the user chose to save to, and returns it. */
/** A project saved where the person typed a name without `.muninn` (Linux dialogs do not add it) gets it. */
function withProjectExtension(file: string | null | undefined): string | null {
  if (!file) {
    return null;
  }
  return /\.muninn(\.json)?$/i.test(file) ? file : `${file}.muninn`;
}

function chosenFile(file: string | null | undefined): string | null {
  if (file) {
    outputs.allowFile(file);
    rememberChosen('files', path.resolve(file));
  }
  return file ?? null;
}

/** What Settings shows about the graphics, asked again each time (the GPU process can fail while Muninn is open). `log` also writes it down. */
async function graphicsInfo(log = false): Promise<GraphicsInfo> {
  const page = mainWindow?.webContents;
  const renderer = page ? await page.executeJavaScript(WEBGL_RENDERER_SCRIPT).then(String, () => '') : '';
  const info: unknown = await app.getGPUInfo('complete').catch(() => null);
  const features = app.getGPUFeatureStatus();
  const graphics = readGraphics({ features, info, renderer, windowing: windowSystem(process.platform, app.commandLine.getSwitchValue('ozone-platform'), process.env) });
  if (log) {
    console.log(graphicsLogLine(graphics, features, renderer));
  }
  return graphics;
}

function registerIpc(): void {
  ipcMain.handle('rpc:call', async (_event, method: string, params: unknown, callId: number) => {
    if (!(RPC_METHODS as readonly string[]).includes(method)) {
      throw new Error(`Method not allowed: ${method}`);
    }
    if (!rpc) {
      throw new Error(tm('main.error.engineNotReady'));
    }
    const refused = outputs.check(method, params);
    if (refused) {
      throw new Error(refused);
    }
    try {
      const result = await rpc.call(method, params, callId);
      if (method === 'project.open' && typeof params === 'object' && params !== null && typeof (params as { path?: unknown }).path === 'string') {
        // A project that opened is saved back to its own file (only once it opened: a failed open must not make any file writable).
        outputs.allowExact((params as { path: string }).path);
      }
      return result;
    } catch (e) {
      // Electron keeps only the message of an error: pack the code and data in it (unpacked by MuninnError in the page).
      const err = e as RpcError;
      const packed = packRpcError({ message: err.message, code: typeof err.code === 'number' ? err.code : -32000, data: err.data as RpcErrorData | undefined });
      if (err.code === CANCELLED_CODE) {
        // Not a failure (a newer edit took its place): Electron writes «Error occurred in handler» for everything thrown here, so the preload throws it.
        return cancelledReply(packed);
      }
      throw new Error(packed);
    }
  });
  ipcMain.on('rpc:cancel', (_event, callId: number) => rpc?.cancel(callId));

  // Optional online map: one tile at a time, only the ones the map of an opted-in project needs (see renderer/src/map/tileFetch.ts for the usage policy).
  ipcMain.handle('map:tile', async (_event, z: number, x: number, y: number): Promise<Uint8Array | null> => {
    const bytes = await fetchTileBytes(z, x, y);
    return bytes ? new Uint8Array(bytes) : null;
  });
  // Starts Muninn again (the page saves first, then asks): the engine is stopped like on a normal quit and a new instance opens.
  ipcMain.handle('app:restart', (event) => {
    if (event.sender !== mainWindow?.webContents) {
      return;
    }
    // from an AppImage, the AppImage itself: the program inside it is gone as soon as this process ends, and Muninn closed without opening again
    const relaunch = (): void => app.relaunch({ execPath: startCommand(process.env, process.execPath), args: process.argv.slice(1) });
    restartApp({ cleanups: [() => modelsManager.cancel(), () => rpc?.stop()], relaunch, exit: (code) => app.exit(code) });
  });
  ipcMain.handle('app:info', (): AppInfo => ({ language: currentLanguage(), version: app.getVersion(), hw: detectHardwareEncoder(), home: os.homedir(), cache: cacheDir, firstRun: process.env.MUNINN_FIRST_RUN === '1', debugHooks }));
  ipcMain.handle('app:graphics', (): Promise<GraphicsInfo> => graphicsInfo());

  ipcMain.handle('launcher:status', (): DesktopIntegrationStatus => launcherStatus());
  ipcMain.handle('launcher:set', (_event, on: unknown): DesktopIntegrationStatus => {
    const appImage = runningAppImage(process.platform, process.env);
    if (appImage) {
      // a muninn.desktop that Muninn did not write (made by hand, or by a package) is never replaced nor removed: Settings says so
      const action = settingsAction(on === true, launcherState(launcherFs.readText(launcherPaths().desktopFile), appImage));
      if (action === 'nothing') {
        return launcherStatus();
      }
      writeConfig({ desktopIntegration: on === true ? 'yes' : 'no' });
      if (action === 'write') {
        installLauncher(appImage);
      } else {
        try {
          if (removeLauncher(launcherFs, launcherPaths())) {
            refreshDesktopDatabases();
          }
        } catch {
          // left as it was: the status below says so
        }
      }
    }
    return launcherStatus();
  });
  ipcMain.handle('language:set', (_event, pref: unknown): LanguageState => {
    writeConfig({ language: pref === 'en' || pref === 'es' ? pref : 'auto' });
    const state = currentLanguage();
    setApplicationMenu();
    // The server keeps its own copy of the language (messages, titles, disc menus); the UI switches by itself from the answer.
    void rpc?.call('app.setLocale', { locale: state.locale }).catch(() => undefined);
    return state;
  });
  ipcMain.handle('fs:size', (_event, p: string): Promise<number> => fs.stat(p).then((s) => s.size, () => 0));

  ipcMain.handle('dialog:folder', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.folder'), properties: ['openDirectory'] });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:songs', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, {
      title: tm('main.dialog.songs'),
      properties: ['openFile', 'multiSelections'],
      filters: [{ name: tm('main.filter.music'), extensions: ['mp3', 'flac', 'wav', 'ogg', 'm4a', 'aac', 'opus'] }],
    });
    return r.canceled ? [] : r.filePaths;
  });
  ipcMain.handle('dialog:photos', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, {
      title: tm('main.dialog.photos'),
      properties: ['openFile', 'multiSelections'],
      filters: [{ name: tm('main.filter.photosVideos'), extensions: [...PHOTO_EXTENSIONS, ...VIDEO_EXTENSIONS].map((e) => e.slice(1)) }],
    });
    return r.canceled ? [] : r.filePaths;
  });
  ipcMain.handle('dialog:lut', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.lut'), properties: ['openFile'], filters: [{ name: tm('main.filter.lut'), extensions: ['cube'] }] });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:shader', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.shader'), properties: ['openFile'], filters: [{ name: tm('main.filter.shader'), extensions: ['glsl', 'frag', 'txt', 'png', 'jpg', 'jpeg'] }] });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:gpx', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.gpx'), properties: ['openFile'], filters: [{ name: tm('main.filter.gpx'), extensions: ['gpx'] }] });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:open-iso', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.isoOpen'), properties: ['openFile'], filters: [{ name: tm('main.filter.iso'), extensions: ['iso'] }] });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:save-iso', async (_event, defaultName: string) => {
    const r = await dialog.showSaveDialog(mainWindow!, {
      title: tm('main.dialog.isoSave'),
      defaultPath: path.join(app.getPath('videos'), `${fileNameFor(defaultName)}.iso`),
      filters: [{ name: tm('main.filter.iso'), extensions: ['iso'] }],
    });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('project:default-path', (_event, name: string) => {
    const dir = process.env.MUNINN_PROJECTS ?? path.join(app.getPath('documents'), 'Muninn');
    mkdirSync(dir, { recursive: true });
    outputs.allowFolder(dir);
    const base = fileNameFor(name);
    // a new film is a `.muninn`; the name of an old `.muninn.json` (or its cover design) is never reused
    const taken = (stem: string): boolean => ['.muninn', '.muninn.json', '.cover.json'].some((ext) => existsSync(path.join(dir, stem + ext)));
    let stem = base;
    for (let n = 2; taken(stem); n++) {
      stem = `${base} ${n}`;
    }
    return path.join(dir, `${stem}.muninn`);
  });
  ipcMain.handle('dialog:project', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, {
      title: tm('main.dialog.projectOpen'),
      properties: ['openFile'],
      filters: [{ name: tm('main.filter.project'), extensions: ['muninn', 'json'] }],
    });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:save-project', async (_event, defaultName: string, copy?: boolean) => {
    const r = await dialog.showSaveDialog(mainWindow!, {
      title: tm(copy ? 'main.dialog.projectCopy' : 'main.dialog.projectSave'),
      defaultPath: path.join(copy ? app.getPath('documents') : os.homedir(), `${fileNameFor(defaultName)}.muninn`),
      filters: [{ name: tm('main.filter.project'), extensions: ['muninn'] }],
    });
    return r.canceled ? null : chosenFile(withProjectExtension(r.filePath));
  });
  // The page says it is listening: a project double-clicked before (or while) Muninn started opens now.
  ipcMain.on('app:open-ready', (event) => {
    const target = event.sender;
    pendingOpen.attach((file) => {
      if (!target.isDestroyed()) {
        target.send('app:open-project', file);
      }
    });
  });
  ipcMain.handle('dialog:save-export', async (_event, defaultName: string, extension?: string) => {
    const ext = (extension ?? 'mp4').replace(/[^a-z0-9]/gi, '').toLowerCase() || 'mp4';
    const r = await dialog.showSaveDialog(mainWindow!, {
      title: tm('main.dialog.exportSave'),
      defaultPath: path.join(app.getPath('videos'), `${fileNameFor(defaultName)}.${ext}`),
      filters: [{ name: ext === 'mp4' ? tm('main.filter.videoMp4') : tm('main.filter.videoOther', { ext: ext.toUpperCase() }), extensions: [ext] }],
    });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('dialog:save-file', async (_event, defaultName: string, extension: string, title: string) => {
    const ext = extension.replace(/[^a-z0-9]/gi, '').toLowerCase() || 'wav';
    const r = await dialog.showSaveDialog(mainWindow!, {
      title,
      defaultPath: path.join(app.getPath('music'), `${fileNameFor(defaultName)}.${ext}`),
      filters: [{ name: ext.toUpperCase(), extensions: [ext] }],
    });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('recording:save', async (_event, bytes: ArrayBuffer): Promise<string> => {
    if (!(bytes instanceof ArrayBuffer) || bytes.byteLength > MAX_RECORDING_BYTES) {
      throw new Error(tm('main.error.recordingTooLong'));
    }
    const dir = path.join(cacheDir, 'recordings');
    await fs.mkdir(dir, { recursive: true });
    const file = path.join(dir, `rec-${Date.now()}.webm`);
    await fs.writeFile(file, Buffer.from(bytes));
    return file;
  });
  ipcMain.handle('fs:classify', (_event, paths: string[]): Promise<PathInfo[]> =>
    Promise.all(paths.map(async (p) => {
      try {
        if ((await fs.stat(p)).isDirectory()) {
          return { path: p, kind: 'folder' as const };
        }
        const ext = path.extname(p).toLowerCase();
        if (AUDIO_EXTENSIONS.has(ext)) {
          return { path: p, kind: 'audio' as const };
        }
        if (PHOTO_EXTENSIONS.has(ext)) {
          return { path: p, kind: 'photo' as const };
        }
        if (VIDEO_EXTENSIONS.has(ext)) {
          return { path: p, kind: 'video' as const };
        }
        if (p.toLowerCase().endsWith('.json') || ext === '.muninn') {
          return { path: p, kind: 'project' as const };
        }
      } catch {
        // fall through
      }
      return { path: p, kind: 'other' as const };
    })),
  );
  // Only what the app wrote or the user chose (a saved film, a log of the app): the page cannot reveal or start any other file.
  ipcMain.on('shell:show', (_event, p: unknown) => {
    if (outputs.mayReveal(p)) {
      shell.showItemInFolder(p as string);
    }
  });
  // Opens a finished film (or a log) with the system's own program (shell.openPath resolves to an error text, empty when it worked).
  ipcMain.handle('shell:open-path', (_event, p: unknown): Promise<string> => (outputs.mayOpen(p) ? shell.openPath(p as string) : Promise.resolve(tm('main.error.cannotOpen'))));
  // Muninn's licence and the third-party notices: the copies shipped in the resources folder (the repository root when not packaged).
  // Resolves true when the file was opened; the page falls back to the web copy otherwise.
  ipcMain.handle('legal:open', async (_event, name: unknown): Promise<boolean> => {
    if (name !== 'LICENSE' && name !== 'THIRD_PARTY_NOTICES.md') {
      return false;
    }
    const file = path.join(RpcClient.packagedRoot() ?? path.resolve(__dirname, '..', '..'), name);
    if (!existsSync(file)) {
      return false;
    }
    return (await shell.openPath(file)) === '';
  });
  ipcMain.on('shell:open-url', (_event, url: string) => {
    if (/^https:\/\//.test(url)) {
      void shell.openExternal(url);
    }
  });
  ipcMain.handle('dialog:save-as', async (_event, defaultName: string, ext: string, label: string) => {
    // A PDF (the photobook) is a document: it starts in Documents, not in Videos.
    const pdf = ext === 'pdf';
    const r = await dialog.showSaveDialog(mainWindow!, { title: pdf ? tm('main.dialog.savePdf') : tm('main.dialog.saveAs'), defaultPath: path.join(app.getPath(pdf ? 'documents' : 'videos'), `${fileNameFor(defaultName)}.${ext}`), filters: [{ name: label, extensions: [ext] }] });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  const pickOutputFolder = async (): Promise<string | null> => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.outFolder'), properties: ['openDirectory', 'createDirectory'] });
    const folder = r.canceled ? null : (r.filePaths[0] ?? null);
    if (folder) {
      outputs.allowFolder(folder);
      rememberChosen('folders', path.resolve(folder));
    }
    return folder;
  };
  ipcMain.handle('dialog:out-folder', pickOutputFolder);
  // Several videos at once (one for each section): the folder is asked for once, and nothing that is already there is written over.
  ipcMain.handle('dialog:out-files', async (_event, names: string[], ext: string) => {
    const folder = await pickOutputFolder();
    return folder && freePaths(path.resolve(folder), names.map(fileNameFor), String(ext).replace(/[^a-z0-9]/gi, ''), existsSync);
  });
  ipcMain.handle('dialog:file', async (_event, kind: 'image' | 'video' | 'audio') => {
    const filters =
      kind === 'audio'
        ? [{ name: tm('main.filter.music'), extensions: ['mp3', 'flac', 'wav', 'ogg', 'm4a', 'aac', 'opus'] }]
        : kind === 'video'
          ? [{ name: tm('main.filter.videos'), extensions: [...VIDEO_EXTENSIONS].map((e) => e.slice(1)) }]
          : [{ name: tm('main.filter.photos'), extensions: [...PHOTO_EXTENSIONS].map((e) => e.slice(1)) }];
    const r = await dialog.showOpenDialog(mainWindow!, { title: kind === 'audio' ? tm('main.dialog.song') : kind === 'video' ? tm('main.dialog.video') : tm('main.dialog.photo'), properties: ['openFile'], filters });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:media-file', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, {
      title: tm('main.dialog.media'),
      properties: ['openFile'],
      filters: [
        { name: tm('main.filter.audioVideo'), extensions: [...AUDIO_EXTENSIONS, ...VIDEO_EXTENSIONS].map((e) => e.slice(1)) },
        { name: tm('main.filter.allFiles'), extensions: ['*'] },
      ],
    });
    return r.canceled ? null : chosenFile(r.filePaths[0]);
  });
  ipcMain.handle('store:read', (_event, name: unknown) => (isStoreName(name) ? readStore(app.getPath('userData'), name) : null));
  ipcMain.handle('store:write', (_event, name: unknown, value: unknown) => {
    if (isStoreName(name)) {
      writeStore(app.getPath('userData'), name, value);
    }
  });
  ipcMain.handle('power:request', async (_event, action: unknown) => {
    if (!isPowerAction(action)) {
      throw new Error('Unknown power action');
    }
    await requestPower(action, {
      platform: process.platform,
      runner: runPowerCommand,
      fakeFile: process.env.MUNINN_FAKE_POWER === '1' ? (process.env.MUNINN_FAKE_POWER_FILE ?? path.join(app.getPath('userData'), 'fake-power.log')) : null,
    });
  });
  ipcMain.handle('power:keep-awake', (_event, reason: string, on: boolean) => {
    setAwake(String(reason), on === true);
  });
  ipcMain.handle('recent:list', () => readRecent());
  ipcMain.handle('recent:add', (_event, entry: { path: string; name: string; cover?: string | null; seconds?: number | null }) =>
    recentChanges(async () => {
      const list = await readRecent();
      const before = list.find((r) => r.path === entry.path);
      // A save that knows nothing new about the cover or the length keeps what the entry already had.
      const merged: RecentProject = { ...entry, cover: entry.cover ?? before?.cover ?? null, seconds: entry.seconds ?? before?.seconds ?? null, openedAt: Date.now() };
      await writeRecent([merged, ...list.filter((r) => r.path !== entry.path)]);
    }),
  );
  ipcMain.handle('dialog:models-folder', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.modelsFolder'), properties: ['openDirectory'] });
    const dir = r.canceled ? null : (r.filePaths[0] ?? null);
    if (dir) {
      writeConfig({ modelsDir: dir });
      // The server reads MUNINN_MODELS when it starts: the next call starts a new one with the chosen folder. The UI is told, so it sends again
      // what the server keeps only in memory (the transition preferences).
      rpc?.stop();
      mainWindow?.webContents.send('rpc:event', { method: 'engine.restarted', params: {} });
    }
    return dir;
  });
  ipcMain.handle('models:states', async (): Promise<ModelsSnapshot> => {
    const dir = await modelsDirectory();
    return { dir, packs: await packStates(dir), download: modelsManager.current() };
  });
  // Only pack ids of the bundled list are accepted: the page never chooses an address or a path.
  ipcMain.handle('models:download', (_event, ids: unknown): Promise<ModelsDownloadResult> => modelsManager.start(ids));
  ipcMain.on('models:cancel', () => {
    modelsManager.cancel();
  });
  registerModelRemoval(ipcMain, { getDir: () => modelsDirectory(), busy: () => modelsManager.current() !== null });
  ipcMain.handle('library:state', (): LibraryDownloadState => ({ downloadable: libraryDownloadable(LIBRARY_PACKAGE), size: LIBRARY_PACKAGE.size, running: libraryManager.current() }));
  ipcMain.handle('library:download', (): Promise<LibraryDownloadResult> => libraryManager.start());
  ipcMain.on('library:cancel', () => libraryManager.cancel());
  ipcMain.handle('recent:remove', (_event, p: string) => recentChanges(async () => writeRecent((await readRecent()).filter((r) => r.path !== p))));
}

/** The AI-model download (one at a time); it remembers what is running for a page that opens meanwhile. */
const modelsManager = new ModelDownloadManager({ getDir: () => modelsDirectory(), send: (channel, payload) => mainWindow?.webContents.send(channel, payload) });

/** The sound library download (one at a time). */
const libraryManager = new LibraryDownloadManager({ getDir: () => libraryDirectory(), send: (channel, payload) => mainWindow?.webContents.send(channel, payload) });

/** The sound library folder the engine reads (`<tools>/library`), asked of the engine like the models folder. */
async function libraryDirectory(): Promise<string> {
  const reply = (await rpc?.call('audio.tools', {})) as { library?: { folder?: unknown } } | undefined;
  const dir = reply?.library?.folder;
  if (typeof dir !== 'string' || dir.length === 0 || !path.isAbsolute(dir)) {
    throw new Error('the engine did not say where the sound library goes');
  }
  return dir;
}

/** The models folder the engine reads: asked of the engine so the downloader and the analysis always agree. */
async function modelsDirectory(): Promise<string> {
  const reply = (await rpc?.call('models.status', {})) as { dir?: unknown } | undefined;
  if (typeof reply?.dir !== 'string' || reply.dir.length === 0) {
    throw new Error('the engine did not say where the models folder is');
  }
  return reply.dir;
}

const MIME: Record<string, string> = {
  '.mp4': 'video/mp4',
  '.wav': 'audio/wav',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.png': 'image/png',
  '.webp': 'image/webp',
  '.mp3': 'audio/mpeg',
  '.m4a': 'audio/mp4',
  '.aac': 'audio/aac',
  '.flac': 'audio/flac',
  '.ogg': 'audio/ogg',
  '.opus': 'audio/ogg',
};

/** Serves a file with byte ranges: a <video> can only seek (and show a frame in the middle of a clip) when the server answers 206. */
function serveFile(file: string, size: number, request: Request): Response {
  const type = MIME[path.extname(file).toLowerCase()] ?? 'application/octet-stream';
  // The UI loads these with crossOrigin="anonymous" (WebGL needs untainted pixels), so the answer must allow it. Only this app's window can
  // reach the scheme at all, so "*" opens nothing to anyone else.
  const headers: Record<string, string> = { 'Content-Type': type, 'Accept-Ranges': 'bytes', 'Access-Control-Allow-Origin': '*', 'Cache-Control': 'no-store' };
  const match = /^bytes=(\d*)-(\d*)$/.exec(request.headers.get('range') ?? '');
  if (!match || (match[1] === '' && match[2] === '')) {
    return new Response(Readable.toWeb(createReadStream(file)) as ReadableStream, { status: 200, headers: { ...headers, 'Content-Length': String(size) } });
  }
  let start = match[1] === '' ? Math.max(0, size - Number(match[2])) : Number(match[1]);
  let end = match[1] === '' || match[2] === '' ? size - 1 : Math.min(size - 1, Number(match[2]));
  if (start >= size || start > end) {
    return new Response('Range not satisfiable', { status: 416, headers: { ...headers, 'Content-Range': `bytes */${size}` } });
  }
  start = Math.max(0, start);
  end = Math.max(start, end);
  return new Response(Readable.toWeb(createReadStream(file, { start, end })) as ReadableStream, {
    status: 206,
    headers: { ...headers, 'Content-Length': String(end - start + 1), 'Content-Range': `bytes ${start}-${end}/${size}` },
  });
}

function registerFileProtocol(): void {
  protocol.handle('muninn-file', async (request) => {
    let file: { path: string; size: number } | null = null;
    try {
      // the cache folder, plus the pictures of imported luma transitions (they live next to the imported shaders)
      file = await cacheFileFor(new URL(request.url).pathname, cacheDir, [shadersDir]);
    } catch {
      file = null;
    }
    if (!file) {
      return new Response('Not found', { status: 404, headers: { 'Access-Control-Allow-Origin': '*' } });
    }
    try {
      return serveFile(file.path, file.size, request);
    } catch {
      return new Response('Not found', { status: 404, headers: { 'Access-Control-Allow-Origin': '*' } });
    }
  });
}

/** Asks the UI to finish saving before the window closes, and waits for its answer (see `FlushWait`). */
function askUiToFlush(win: BrowserWindow): FlushWait {
  const token = Math.random().toString(36).slice(2);
  const mine = (event: Electron.IpcMainEvent, answer: string): boolean => answer === token && event.sender === win.webContents;
  const onReply = (event: Electron.IpcMainEvent, answer: string, reply: CloseReply): void => {
    if (mine(event, answer)) {
      wait.replied(reply);
    }
  };
  const onAlive = (event: Electron.IpcMainEvent, answer: string): void => {
    if (mine(event, answer)) {
      wait.alive();
    }
  };
  const wait = new FlushWait(
    () => win.isDestroyed() || win.webContents.isCrashed(),
    () => {
      ipcMain.removeListener('app:flushed', onReply);
      ipcMain.removeListener('app:flushing', onAlive);
    },
  );
  ipcMain.on('app:flushed', onReply);
  ipcMain.on('app:flushing', onAlive);
  if (!win.webContents.isCrashed()) {
    win.webContents.send('app:flush', token);
  }
  return wait;
}

let closeAllowed = false;
let closeAsked = false;
/** The wait for the page's last save, while it lasts. */
let flushWait: FlushWait | null = null;

/**
 * Closing the window: the last edits are saved first, and a running export (or unsaved work, or a save that takes long) asks before it is thrown away.
 * While the save goes on the page says so; closing again asks at once instead of waiting for it (R4-2).
 */
async function closeWhenSafe(win: BrowserWindow): Promise<void> {
  if (closeAsked) {
    flushWait?.closeAgain();
    return;
  }
  closeAsked = true;
  try {
    flushWait = askUiToFlush(win);
    const reply = await flushWait.result;
    flushWait = null;
    const question = closeQuestion(reply);
    if (question && !win.isDestroyed()) {
      const r = await dialog.showMessageBox(win, {
        type: 'warning',
        title: 'Muninn',
        // the drawing for that size on Windows, which shows it at 32 px
        icon: process.platform === 'win32' ? iconPng(32) : windowIcon(),
        buttons: [tm('main.close.stay'), tm('main.close.anyway')],
        defaultId: 0,
        cancelId: 0,
        message: question.message,
        detail: question.detail,
      });
      if (r.response !== 1) {
        if (!win.isDestroyed()) {
          // the window stays: the page takes its «saving before closing» away, even if that save is still going
          win.webContents.send('app:close-kept');
        }
        return;
      }
    }
    closeAllowed = true;
    if (!win.isDestroyed()) {
      win.close();
    }
  } finally {
    flushWait = null;
    closeAsked = false;
  }
}

/**
 * The application menu. macOS always shows one (Electron's default has Reload and the developer tools): the standard app, Edit and Window
 * menus instead, translated; Edit also makes copy and paste work in text fields. The other systems have no menu bar. Reload and the
 * developer tools only when running from the repository.
 */
function setApplicationMenu(): void {
  if (process.platform !== 'darwin') {
    Menu.setApplicationMenu(null);
    return;
  }
  const name = app.name;
  const template: MenuItemConstructorOptions[] = [
    {
      label: name,
      submenu: [
        { role: 'about', label: tm('main.menu.about', { name }) },
        { type: 'separator' },
        { role: 'services', label: tm('main.menu.services') },
        { type: 'separator' },
        { role: 'hide', label: tm('main.menu.hide', { name }) },
        { role: 'hideOthers', label: tm('main.menu.hideOthers') },
        { role: 'unhide', label: tm('main.menu.showAll') },
        { type: 'separator' },
        { role: 'quit', label: tm('main.menu.quit', { name }) },
      ],
    },
    {
      label: tm('main.menu.edit'),
      submenu: [
        { role: 'undo', label: tm('main.menu.undo') },
        { role: 'redo', label: tm('main.menu.redo') },
        { type: 'separator' },
        { role: 'cut', label: tm('main.menu.cut') },
        { role: 'copy', label: tm('main.menu.copy') },
        { role: 'paste', label: tm('main.menu.paste') },
        { role: 'delete', label: tm('main.menu.delete') },
        { role: 'selectAll', label: tm('main.menu.selectAll') },
      ],
    },
    {
      label: tm('main.menu.window'),
      role: 'window',
      submenu: [
        { role: 'minimize', label: tm('main.menu.minimise') },
        { role: 'zoom', label: tm('main.menu.zoom') },
        { type: 'separator' },
        { role: 'front', label: tm('main.menu.front') },
      ],
    },
  ];
  if (!app.isPackaged) {
    template.push({ role: 'viewMenu' });
  }
  Menu.setApplicationMenu(Menu.buildFromTemplate(template));
}

function createWindow(): void {
  const saved = savedBounds();
  const min = minimumWindowSize();
  const area = screen.getPrimaryDisplay().workAreaSize;
  mainWindow = new BrowserWindow({
    width: saved?.width ?? Math.min(1440, area.width),
    height: saved?.height ?? Math.min(900, area.height),
    ...(saved ? { x: saved.x, y: saved.y } : {}),
    minWidth: min.width,
    minHeight: min.height,
    show: false,
    backgroundColor: '#0a0c11',
    title: 'Muninn',
    // Windows takes the one of Muninn.exe, which has its own drawing for 16 and 32 px: a PNG here would be shrunk instead
    ...(process.platform === 'win32' && app.isPackaged ? {} : { icon: windowIcon() }),
    autoHideMenuBar: true,
    webPreferences: {
      preload: path.join(__dirname, 'preload.cjs'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      backgroundThrottling: false,
      additionalArguments: [...(debugHooks ? ['--muninn-debug-hooks'] : []), ...(process.env.MUNINN_PHOTO_PARTS === '1' ? ['--muninn-photo-parts'] : [])],
    },
  });
  if (saved?.maximized) {
    mainWindow.maximize();
  }
  let shown = false;
  const showWindow = (): void => {
    if (shown || !mainWindow) {
      return;
    }
    shown = true;
    mainWindow.show();
    // A moment later, so the question comes over a drawn window.
    setTimeout(() => {
      if (mainWindow) {
        void offerDesktopIntegration(mainWindow).catch(() => undefined);
      }
    }, 1500);
    // one line in the log, well after the window is up so that it never delays the start
    setTimeout(() => void graphicsInfo(true).catch(() => undefined), 4000).unref();
  };
  mainWindow.once('ready-to-show', showWindow);
  // On Wayland without GPU compositing a hidden window may never be painted, and then «ready-to-show» never comes: Muninn ran with no window at all.
  mainWindow.webContents.once('did-finish-load', () => setTimeout(showWindow, 250));
  // Remember where the window is and how big (not while it is maximised or full screen: then the normal bounds are kept).
  let saveTimer: NodeJS.Timeout | null = null;
  const remember = (): void => {
    if (saveTimer) {
      clearTimeout(saveTimer);
    }
    saveTimer = setTimeout(() => {
      const w = mainWindow;
      if (!w || w.isDestroyed() || w.isMinimized() || w.isFullScreen()) {
        return;
      }
      const maximized = w.isMaximized();
      const b = maximized ? (readConfig().window ?? w.getNormalBounds()) : w.getBounds();
      writeConfig({ window: { x: b.x, y: b.y, width: b.width, height: b.height, maximized } });
    }, 400);
  };
  mainWindow.on('resize', remember);
  mainWindow.on('move', remember);
  mainWindow.on('maximize', remember);
  mainWindow.on('unmaximize', remember);
  const win = mainWindow;
  // a reload: files asked for meanwhile wait until the new page listens
  win.webContents.on('did-start-loading', () => pendingOpen.detach());
  win.on('close', (event) => {
    if (closeAllowed) {
      return;
    }
    event.preventDefault();
    void closeWhenSafe(win);
  });
  win.on('closed', () => {
    if (mainWindow === win) {
      mainWindow = null;
    }
  });
  // The page died (out of memory on a huge project, a GPU crash): offer to load it again instead of leaving a blank window.
  win.webContents.on('render-process-gone', (_event, details) => {
    if (details.reason === 'clean-exit' || win.isDestroyed()) {
      return;
    }
    void dialog
      .showMessageBox(win, {
        type: 'error',
        title: 'Muninn',
        buttons: [tm('main.crash.reload'), tm('main.crash.quit')],
        defaultId: 0,
        cancelId: 1,
        message: tm('main.crash.message'),
        detail: tm('main.crash.detail'),
      })
      .then((r) => {
        if (win.isDestroyed()) {
          return;
        }
        if (r.response === 0) {
          win.webContents.reload();
        } else {
          closeAllowed = true;
          win.close();
        }
      });
  });
  // Nothing outside the app is ever loaded or opened in a window of its own.
  mainWindow.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  mainWindow.webContents.on('will-navigate', (event, url) => {
    if (!devUrl || !url.startsWith(devUrl)) {
      event.preventDefault();
    }
  });
  if (devUrl) {
    void mainWindow.loadURL(devUrl);
  } else {
    void mainWindow.loadFile(path.join(__dirname, '..', 'dist', 'index.html'));
  }
}

void app.whenReady().then(() => {
  if (!app.hasSingleInstanceLock()) {
    return;
  }
  // The only thing the app may ask for is the microphone (voice-over), and only for audio.
  const micOnly = (permission: string, details: { mediaTypes?: string[] }): boolean => permission === 'media' && (details.mediaTypes ?? []).every((t) => t === 'audio');
  session.defaultSession.setPermissionRequestHandler((_wc, permission, callback, details) => callback(micOnly(permission, details as { mediaTypes?: string[] })));
  session.defaultSession.setPermissionCheckHandler((_wc, permission, _origin, details) => permission === 'media' && (details as { mediaType?: string }).mediaType === 'audio');
  rpc = new RpcClient(
    repoRoot,
    cacheDir,
    (method, params) => {
      mainWindow?.webContents.send('rpc:event', { method, params });
    },
    () => {
      // The folder chosen on the check screen; a MUNINN_MODELS already set in the environment wins.
      const dir = readConfig().modelsDir;
      return { MUNINN_LANG: currentLanguage().locale, ...(dir ? { MUNINN_MODELS: dir } : {}) };
    },
  );
  allowQueuedOutputs();
  registerIpc();
  registerFileProtocol();
  currentLanguage();
  setApplicationMenu();
  createWindow();
});


app.on('window-all-closed', () => {
  modelsManager.cancel();
  libraryManager.cancel();
  rpc?.stop();
  // the last save puts the film in the recent list: that write ends first
  void recentChanges(async () => undefined).finally(() => app.quit());
});
