import { app, BrowserWindow, dialog, ipcMain, powerSaveBlocker, protocol, screen, shell, session } from 'electron';
import { spawn, spawnSync } from 'node:child_process';
import { createReadStream, existsSync, mkdirSync, readFileSync, renameSync, statSync, writeFileSync } from 'node:fs';
import { Readable } from 'node:stream';
import os from 'node:os';
import path from 'node:path';
import { RPC_METHODS, type AppInfo, type ModelsDownloadResult, type ModelsSnapshot, type PathInfo, type RecentProject } from '../shared/api';
import { ModelDownloadManager, packStates } from './modelDownloader';
import { cacheFileFor, OutputGuard } from './guards';
import { RpcClient, type RpcError } from './rpcClient';
import { languageState, setMainLocale, tm, type LanguageState } from './language';
import type { LanguagePref } from '../shared/i18n';
import { appCacheDir, shadersDir as defaultShadersDir, type PlatformEnv } from './platformPaths';
import { packRpcError, type RpcErrorData } from '../shared/rpcError';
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
  app.commandLine.appendSwitch('ozone-platform-hint', 'auto');
}
app.commandLine.appendSwitch('use-angle', process.env.MUNINN_ANGLE ?? 'gl');
app.commandLine.appendSwitch('ignore-gpu-blocklist');
app.commandLine.appendSwitch('autoplay-policy', 'no-user-gesture-required');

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

// One Muninn at a time per profile: two would share the cache and the recent list, and could save over each other's project.
if (!app.requestSingleInstanceLock()) {
  app.quit();
} else {
  app.on('second-instance', () => {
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

/** The queue of a previous run lists where its jobs write (`allow`): the user chose those places then, so «Reanudar» may use them again. */
function allowQueuedOutputs(): void {
  const saved = readStore(app.getPath('userData'), 'queue') as { jobs?: { allow?: unknown }[] } | null;
  for (const job of saved?.jobs ?? []) {
    for (const file of Array.isArray(job.allow) ? job.allow : []) {
      if (typeof file === 'string' && path.isAbsolute(file)) {
        outputs.allowFile(file);
      }
    }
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

function readRecent(): RecentProject[] {
  try {
    return (JSON.parse(readFileSync(recentFile(), 'utf8')) as RecentProject[]).filter((r) => existsSync(r.path));
  } catch {
    return [];
  }
}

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

/** The saved window place, only when it still lands on a screen that is connected (a removed monitor must not hide the window). */
function savedBounds(): WindowBounds | null {
  const w = readConfig().window;
  if (!w || ![w.x, w.y, w.width, w.height].every((n) => Number.isFinite(n)) || w.width < 1100 || w.height < 640) {
    return null;
  }
  const visible = screen.getAllDisplays().some((d) => {
    const a = d.workArea;
    return w.x + 80 < a.x + a.width && w.x + w.width - 80 > a.x && w.y + 40 < a.y + a.height && w.y + 40 > a.y - 1;
  });
  return visible ? w : null;
}

function writeRecent(list: RecentProject[]): void {
  mkdirSync(path.dirname(recentFile()), { recursive: true });
  // Written next to it and renamed: a crash in the middle never leaves a broken list.
  const temp = `${recentFile()}.${process.pid}.tmp`;
  writeFileSync(temp, JSON.stringify(list.slice(0, 8), null, 2));
  renameSync(temp, recentFile());
}

/** Remembers a path the user chose to save to, and returns it. */
function chosenFile(file: string | null | undefined): string | null {
  if (file) {
    outputs.allowFile(file);
  }
  return file ?? null;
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
    if (method === 'project.open' && typeof params === 'object' && params !== null && typeof (params as { path?: unknown }).path === 'string') {
      // A project that is opened is saved back to its own file.
      outputs.allowExact((params as { path: string }).path);
    }
    try {
      return await rpc.call(method, params, callId);
    } catch (e) {
      // Electron keeps only the message of an error: pack the code and data in it (unpacked by MuninnError in the page).
      const err = e as RpcError;
      throw new Error(packRpcError({ message: err.message, code: typeof err.code === 'number' ? err.code : -32000, data: err.data as RpcErrorData | undefined }));
    }
  });
  ipcMain.on('rpc:cancel', (_event, callId: number) => rpc?.cancel(callId));

  // Optional online map: one tile at a time, only the ones the map of an opted-in project needs (see renderer/src/map/tileFetch.ts for the usage policy).
  ipcMain.handle('map:tile', async (_event, z: number, x: number, y: number): Promise<Uint8Array | null> => {
    const bytes = await fetchTileBytes(z, x, y);
    return bytes ? new Uint8Array(bytes) : null;
  });
  ipcMain.handle('app:info', (): AppInfo => ({ language: currentLanguage(), version: app.getVersion(), hw: detectHardwareEncoder(), home: os.homedir(), cache: cacheDir, firstRun: process.env.MUNINN_FIRST_RUN === '1', debugHooks }));

  ipcMain.handle('language:set', (_event, pref: unknown): LanguageState => {
    writeConfig({ language: pref === 'en' || pref === 'es' ? pref : 'auto' });
    const state = currentLanguage();
    // The server keeps its own copy of the language (messages, titles, disc menus); the UI switches by itself from the answer.
    void rpc?.call('app.setLocale', { locale: state.locale }).catch(() => undefined);
    return state;
  });
  ipcMain.handle('fs:size', (_event, p: string): number => {
    try {
      return statSync(p).size;
    } catch {
      return 0;
    }
  });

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
      defaultPath: path.join(app.getPath('videos'), `${safeFileName(defaultName)}.iso`),
      filters: [{ name: tm('main.filter.iso'), extensions: ['iso'] }],
    });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('project:default-path', (_event, name: string) => {
    const dir = process.env.MUNINN_PROJECTS ?? path.join(app.getPath('documents'), 'Muninn');
    mkdirSync(dir, { recursive: true });
    outputs.allowFolder(dir);
    const base = safeFileName(name);
    let candidate = path.join(dir, `${base}.muninn.json`);
    for (let n = 2; existsSync(candidate); n++) {
      candidate = path.join(dir, `${base} ${n}.muninn.json`);
    }
    return candidate;
  });
  ipcMain.handle('dialog:project', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, {
      title: tm('main.dialog.projectOpen'),
      properties: ['openFile'],
      filters: [{ name: tm('main.filter.project'), extensions: ['json'] }],
    });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:save-project', async (_event, defaultName: string) => {
    const r = await dialog.showSaveDialog(mainWindow!, {
      title: tm('main.dialog.projectSave'),
      defaultPath: path.join(os.homedir(), `${safeFileName(defaultName)}.muninn.json`),
      filters: [{ name: tm('main.filter.project'), extensions: ['json'] }],
    });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('dialog:save-export', async (_event, defaultName: string, extension?: string) => {
    const ext = (extension ?? 'mp4').replace(/[^a-z0-9]/gi, '').toLowerCase() || 'mp4';
    const r = await dialog.showSaveDialog(mainWindow!, {
      title: tm('main.dialog.exportSave'),
      defaultPath: path.join(app.getPath('videos'), `${safeFileName(defaultName)}.${ext}`),
      filters: [{ name: ext === 'mp4' ? tm('main.filter.videoMp4') : tm('main.filter.videoOther', { ext: ext.toUpperCase() }), extensions: [ext] }],
    });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('dialog:save-file', async (_event, defaultName: string, extension: string, title: string) => {
    const ext = extension.replace(/[^a-z0-9]/gi, '').toLowerCase() || 'wav';
    const r = await dialog.showSaveDialog(mainWindow!, {
      title,
      defaultPath: path.join(app.getPath('music'), `${safeFileName(defaultName)}.${ext}`),
      filters: [{ name: ext.toUpperCase(), extensions: [ext] }],
    });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('recording:save', (_event, bytes: ArrayBuffer): string => {
    if (!(bytes instanceof ArrayBuffer) || bytes.byteLength > MAX_RECORDING_BYTES) {
      throw new Error(tm('main.error.recordingTooLong'));
    }
    const dir = path.join(cacheDir, 'recordings');
    mkdirSync(dir, { recursive: true });
    const file = path.join(dir, `rec-${Date.now()}.webm`);
    writeFileSync(file, Buffer.from(bytes));
    return file;
  });
  ipcMain.handle('fs:classify', (_event, paths: string[]): PathInfo[] =>
    paths.map((p) => {
      try {
        const st = statSync(p);
        if (st.isDirectory()) {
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
        if (p.toLowerCase().endsWith('.json')) {
          return { path: p, kind: 'project' as const };
        }
      } catch {
        // fall through
      }
      return { path: p, kind: 'other' as const };
    }),
  );
  ipcMain.on('shell:show', (_event, p: string) => shell.showItemInFolder(p));
  // Opens a finished film with the system's own player (shell.openPath resolves to an error text, empty when it worked).
  ipcMain.handle('shell:open-path', (_event, p: string): Promise<string> => shell.openPath(p));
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
    const r = await dialog.showSaveDialog(mainWindow!, { title: tm('main.dialog.saveAs'), defaultPath: path.join(app.getPath('videos'), `${safeFileName(defaultName)}.${ext}`), filters: [{ name: label, extensions: [ext] }] });
    return r.canceled ? null : chosenFile(r.filePath);
  });
  ipcMain.handle('dialog:out-folder', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.outFolder'), properties: ['openDirectory', 'createDirectory'] });
    const folder = r.canceled ? null : (r.filePaths[0] ?? null);
    if (folder) {
      outputs.allowFolder(folder);
    }
    return folder;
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
  ipcMain.handle('recent:add', (_event, entry: { path: string; name: string; cover?: string | null; seconds?: number | null }) => {
    const before = readRecent().find((r) => r.path === entry.path);
    // A save that knows nothing new about the cover or the length keeps what the entry already had.
    const merged: RecentProject = { ...entry, cover: entry.cover ?? before?.cover ?? null, seconds: entry.seconds ?? before?.seconds ?? null, openedAt: Date.now() };
    writeRecent([merged, ...readRecent().filter((r) => r.path !== entry.path)]);
  });
  ipcMain.handle('dialog:models-folder', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: tm('main.dialog.modelsFolder'), properties: ['openDirectory'] });
    const dir = r.canceled ? null : (r.filePaths[0] ?? null);
    if (dir) {
      writeConfig({ modelsDir: dir });
      // The server reads MUNINN_MODELS when it starts: the next call starts a new one with the chosen folder.
      rpc?.stop();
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
  ipcMain.handle('recent:remove', (_event, p: string) => {
    writeRecent(readRecent().filter((r) => r.path !== p));
  });
}

/** The AI-model download (one at a time); it remembers what is running for a page that opens meanwhile. */
const modelsManager = new ModelDownloadManager({ getDir: () => modelsDirectory(), send: (channel, payload) => mainWindow?.webContents.send(channel, payload) });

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
};

/** Serves a file with byte ranges: a <video> can only seek (and show a frame in the middle of a clip) when the server answers 206. */
function serveFile(file: string, request: Request): Response {
  const size = statSync(file).size;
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
  protocol.handle('muninn-file', (request) => {
    let file: string | null = null;
    try {
      // the cache folder, plus the pictures of imported luma transitions (they live next to the imported shaders)
      file = cacheFileFor(new URL(request.url).pathname, cacheDir, [shadersDir]);
    } catch {
      file = null;
    }
    if (!file) {
      return new Response('Not found', { status: 404, headers: { 'Access-Control-Allow-Origin': '*' } });
    }
    try {
      return serveFile(file, request);
    } catch {
      return new Response('Not found', { status: 404, headers: { 'Access-Control-Allow-Origin': '*' } });
    }
  });
}

/** What the UI answers when the window is about to close: changes it could not save, or an export or a disc in progress. */
interface CloseReply {
  unsaved: boolean;
  busy: string | null;
}

/** Asks the UI to finish saving before the window closes; null when it does not answer in time (crashed, hung). */
function askUiToFlush(win: BrowserWindow, timeoutMs: number): Promise<CloseReply | null> {
  return new Promise((resolve) => {
    if (win.webContents.isCrashed()) {
      resolve(null);
      return;
    }
    const token = Math.random().toString(36).slice(2);
    const onReply = (event: Electron.IpcMainEvent, answer: string, reply: CloseReply): void => {
      if (answer !== token || event.sender !== win.webContents) {
        return;
      }
      clearTimeout(timer);
      ipcMain.removeListener('app:flushed', onReply);
      resolve(reply);
    };
    const timer = setTimeout(() => {
      ipcMain.removeListener('app:flushed', onReply);
      resolve(null);
    }, timeoutMs);
    ipcMain.on('app:flushed', onReply);
    win.webContents.send('app:flush', token);
  });
}

let closeAllowed = false;
let closeAsked = false;

/** Closing the window: the last edits are saved first, and a running export (or unsaved work) asks before it is thrown away. */
async function closeWhenSafe(win: BrowserWindow): Promise<void> {
  if (closeAsked) {
    return;
  }
  closeAsked = true;
  try {
    const reply = await askUiToFlush(win, 10000);
    if (reply && (reply.busy || reply.unsaved)) {
      const r = await dialog.showMessageBox(win, {
        type: 'warning',
        title: 'Muninn',
    icon: path.join(__dirname, '..', 'dist', 'icon.png'),
        buttons: [tm('main.close.stay'), tm('main.close.anyway')],
        defaultId: 0,
        cancelId: 0,
        message: reply.busy ? tm('main.close.busy', { task: reply.busy }) : tm('main.close.unsaved'),
        detail: reply.busy ? '' : tm('main.close.unsavedDetail'),
      });
      if (r.response !== 1) {
        return;
      }
    }
    closeAllowed = true;
    if (!win.isDestroyed()) {
      win.close();
    }
  } finally {
    closeAsked = false;
  }
}

function createWindow(): void {
  const saved = savedBounds();
  mainWindow = new BrowserWindow({
    width: saved?.width ?? 1440,
    height: saved?.height ?? 900,
    ...(saved ? { x: saved.x, y: saved.y } : {}),
    minWidth: 1100,
    minHeight: 640,
    show: false,
    backgroundColor: '#0a0c11',
    title: 'Muninn',
    icon: path.join(__dirname, '..', 'dist', 'icon.png'),
    autoHideMenuBar: true,
    webPreferences: {
      preload: path.join(__dirname, 'preload.cjs'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      backgroundThrottling: false,
      additionalArguments: debugHooks ? ['--muninn-debug-hooks'] : [],
    },
  });
  mainWindow.removeMenu();
  if (saved?.maximized) {
    mainWindow.maximize();
  }
  mainWindow.once('ready-to-show', () => mainWindow?.show());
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
  createWindow();
});


app.on('window-all-closed', () => {
  modelsManager.cancel();
  rpc?.stop();
  app.quit();
});
