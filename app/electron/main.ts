import { app, BrowserWindow, dialog, ipcMain, net, protocol, shell, session } from 'electron';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { RPC_METHODS, type AppInfo, type PathInfo, type RecentProject } from '../shared/api';
import { RpcClient } from './rpcClient';

const repoRoot = path.resolve(__dirname, '..', '..');
const cacheDir = process.env.MUNINN_APP_CACHE ?? path.join(process.env.XDG_CACHE_HOME ?? path.join(os.homedir(), '.cache'), 'muninn', 'app');
const devUrl = process.env.VITE_DEV_SERVER_URL;

if (process.env.MUNINN_USER_DATA) {
  app.setPath('userData', process.env.MUNINN_USER_DATA);
}
app.commandLine.appendSwitch('ozone-platform-hint', 'auto');
app.commandLine.appendSwitch('use-angle', process.env.MUNINN_ANGLE ?? 'gl');
app.commandLine.appendSwitch('ignore-gpu-blocklist');
app.commandLine.appendSwitch('autoplay-policy', 'no-user-gesture-required');

// Files the UI may load (proxies, thumbnails, mixed audio) live in the cache folder and are served through muninn-file://.
protocol.registerSchemesAsPrivileged([{ scheme: 'muninn-file', privileges: { standard: true, secure: true, supportFetchAPI: true, stream: true, corsEnabled: true } }]);

const AUDIO_EXTENSIONS = new Set(['.mp3', '.flac', '.wav', '.ogg', '.m4a', '.aac', '.opus', '.wma']);
let mainWindow: BrowserWindow | null = null;
let rpc: RpcClient | null = null;

function detectHardwareEncoder(): 'nvenc' | null {
  if (process.env.MUNINN_HW === 'none') {
    return null;
  }
  const probe = spawnSync('ffmpeg', ['-hide_banner', '-encoders'], { encoding: 'utf8' });
  const smi = spawnSync('nvidia-smi', ['-L'], { encoding: 'utf8' });
  return probe.status === 0 && probe.stdout.includes('h264_nvenc') && smi.status === 0 ? 'nvenc' : null;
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

function writeRecent(list: RecentProject[]): void {
  mkdirSync(path.dirname(recentFile()), { recursive: true });
  writeFileSync(recentFile(), JSON.stringify(list.slice(0, 8), null, 2));
}

function registerIpc(): void {
  ipcMain.handle('rpc:call', async (_event, method: string, params: unknown, callId: number) => {
    if (!(RPC_METHODS as readonly string[]).includes(method)) {
      throw new Error(`Method not allowed: ${method}`);
    }
    return rpc?.call(method, params, callId);
  });
  ipcMain.on('rpc:cancel', (_event, callId: number) => rpc?.cancel(callId));

  ipcMain.handle('app:info', (): AppInfo => ({ version: app.getVersion(), hw: detectHardwareEncoder(), home: os.homedir() }));

  ipcMain.handle('dialog:folder', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, { title: 'Elige la carpeta con tus fotos y vídeos', properties: ['openDirectory'] });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:songs', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, {
      title: 'Elige la música',
      properties: ['openFile', 'multiSelections'],
      filters: [{ name: 'Música', extensions: ['mp3', 'flac', 'wav', 'ogg', 'm4a', 'aac', 'opus'] }],
    });
    return r.canceled ? [] : r.filePaths;
  });
  ipcMain.handle('dialog:project', async () => {
    const r = await dialog.showOpenDialog(mainWindow!, {
      title: 'Abrir proyecto',
      properties: ['openFile'],
      filters: [{ name: 'Proyecto de Muninn', extensions: ['json'] }],
    });
    return r.canceled ? null : (r.filePaths[0] ?? null);
  });
  ipcMain.handle('dialog:save-project', async (_event, defaultName: string) => {
    const r = await dialog.showSaveDialog(mainWindow!, {
      title: 'Guardar proyecto',
      defaultPath: path.join(os.homedir(), `${defaultName}.muninn.json`),
      filters: [{ name: 'Proyecto de Muninn', extensions: ['json'] }],
    });
    return r.canceled ? null : (r.filePath ?? null);
  });
  ipcMain.handle('dialog:save-export', async (_event, defaultName: string) => {
    const r = await dialog.showSaveDialog(mainWindow!, {
      title: 'Guardar la película',
      defaultPath: path.join(app.getPath('videos'), `${defaultName}.mp4`),
      filters: [{ name: 'Vídeo MP4', extensions: ['mp4'] }],
    });
    return r.canceled ? null : (r.filePath ?? null);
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
  ipcMain.handle('recent:list', () => readRecent());
  ipcMain.handle('recent:add', (_event, entry: { path: string; name: string }) => {
    writeRecent([{ ...entry, openedAt: Date.now() }, ...readRecent().filter((r) => r.path !== entry.path)]);
  });
  ipcMain.handle('recent:remove', (_event, p: string) => {
    writeRecent(readRecent().filter((r) => r.path !== p));
  });
}

function registerFileProtocol(): void {
  const root = path.resolve(cacheDir) + path.sep;
  protocol.handle('muninn-file', async (request) => {
    const url = new URL(request.url);
    const file = path.resolve(decodeURIComponent(url.pathname));
    if (!file.startsWith(root) || !existsSync(file)) {
      return new Response('Not found', { status: 404 });
    }
    const upstream = await net.fetch(pathToFileURL(file).toString(), { headers: request.headers });
    // The page (file:// or the dev server) is another origin: textures built from these files must not be tainted.
    const headers = new Headers(upstream.headers);
    headers.set('Access-Control-Allow-Origin', '*');
    return new Response(upstream.body, { status: upstream.status, statusText: upstream.statusText, headers });
  });
}

function createWindow(): void {
  mainWindow = new BrowserWindow({
    width: 1440,
    height: 900,
    minWidth: 1100,
    minHeight: 640,
    show: false,
    backgroundColor: '#0a0c11',
    title: 'Muninn',
    autoHideMenuBar: true,
    webPreferences: {
      preload: path.join(__dirname, 'preload.cjs'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      backgroundThrottling: false,
    },
  });
  mainWindow.removeMenu();
  mainWindow.once('ready-to-show', () => mainWindow?.show());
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

app.whenReady().then(() => {
  session.defaultSession.setPermissionRequestHandler((_wc, _permission, callback) => callback(false));
  rpc = new RpcClient(repoRoot, cacheDir, (method, params) => {
    mainWindow?.webContents.send('rpc:event', { method, params });
  });
  registerIpc();
  registerFileProtocol();
  createWindow();
});

app.on('window-all-closed', () => {
  rpc?.stop();
  app.quit();
});
