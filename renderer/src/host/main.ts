// Electron main process of the headless exporter. It only creates a hidden window that runs page.ts.
import { app, BrowserWindow, ipcMain, session } from 'electron';
import path from 'node:path';

// Chromium reorders positional values of renderer command-line arguments, so pass everything as --name=value.
function normaliseArgs(raw: string[]): string[] {
  const out: string[] = [];
  for (let i = 0; i < raw.length; i++) {
    const a = raw[i] as string;
    const next = raw[i + 1];
    if (a.startsWith('--') && !a.includes('=') && next !== undefined && !next.startsWith('--')) {
      out.push(`${a}=${next}`);
      i++;
    } else {
      out.push(a);
    }
  }
  return out;
}
const args = normaliseArgs(process.argv.slice(process.argv.indexOf(__filename) + 1));

// GPU selection can be overridden for experiments: MUNINN_ANGLE=gl|vulkan|swiftshader|default. Without it only Linux forces ANGLE's OpenGL
// backend; Windows keeps Chromium's D3D11 (with WARP behind it) and macOS its Metal backend, which work where a vendor OpenGL driver does not.
const angle = (process.env.MUNINN_ANGLE ?? process.env.PHOTOSTORY_ANGLE) ?? (process.platform === 'linux' ? 'gl' : 'default');
if (angle === 'swiftshader') {
  app.commandLine.appendSwitch('use-angle', 'swiftshader');
  app.commandLine.appendSwitch('enable-unsafe-swiftshader');
} else if (angle !== 'default') {
  app.commandLine.appendSwitch('use-angle', angle);
}
app.commandLine.appendSwitch('ignore-gpu-blocklist');
// Chromium takes 15 s without an answer for a hung driver and kills its graphics process. Where the processor draws, the shaders of a film can take longer to
// compile the first time, and the export ended there («WebGL context lost»). Nobody waits at this window: the person can cancel the export.
app.commandLine.appendSwitch('disable-gpu-watchdog');
app.commandLine.appendSwitch('disable-gpu-vsync');
app.commandLine.appendSwitch('disable-frame-rate-limit');
app.commandLine.appendSwitch('disable-renderer-backgrounding');
app.commandLine.appendSwitch('disable-background-timer-throttling');
app.commandLine.appendSwitch('autoplay-policy', 'no-user-gesture-required');

ipcMain.on('done', (_event, code: number) => {
  app.exit(code);
});
ipcMain.on('log', (_event, line: string) => {
  process.stdout.write(line + '\n');
});

app.whenReady().then(async () => {
  // Chromium fetches a spelling dictionary from the internet for its first window; one that only draws a film writes nothing (switching the checker off is not enough).
  session.defaultSession.setSpellCheckerLanguages([]);
  const win = new BrowserWindow({
    show: false,
    width: 1280,
    height: 720,
    webPreferences: {
      // The export page talks to ffmpeg directly (child processes) to avoid copying 8 MB frames through IPC.
      nodeIntegration: true,
      contextIsolation: false,
      sandbox: false,
      backgroundThrottling: false,
      additionalArguments: args,
    },
  });
  // The page runs with Node: it must never open or navigate to anything else.
  win.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  win.webContents.on('will-navigate', (e) => e.preventDefault());
  win.webContents.on('render-process-gone', (_e, details) => {
    process.stderr.write(`renderer process gone: ${details.reason}\n`);
    app.exit(1);
  });
  await win.loadFile(path.join(__dirname, 'index.html'));
});

app.on('window-all-closed', () => {
  app.quit();
});
