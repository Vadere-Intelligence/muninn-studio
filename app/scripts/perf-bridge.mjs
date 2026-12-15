// The page of the app in a Chromium without a window, for a computer whose session cannot open one (an agent, SSH): the built page (app/dist) and the
// real .NET server, joined by a stand-in of Electron's preload. Chromium draws with the graphics card when it is given the right ANGLE backend
// (macOS: metal), which an Electron without a desktop cannot do.
// What it is not: there is no Electron main process (no stalls of it can be measured), Chromium's version is Playwright's, the calls cross Playwright's
// channel instead of Electron's IPC, and nothing reaches a screen: frames are composed at 60 per second and thrown away.
import { spawn } from 'node:child_process';
import { createReadStream, existsSync, readFileSync, readdirSync, statSync } from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { chromium } from 'playwright-core';

const MIME = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.woff2': 'font/woff2', '.wasm': 'application/wasm', '.json': 'application/json', '.mp4': 'video/mp4', '.wav': 'audio/wav', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.png': 'image/png', '.webp': 'image/webp', '.mp3': 'audio/mpeg' };

/** The page and the files of the cache, from one origin (so the page's security policy stays as it is). */
async function serve(dist, cache) {
  const server = http.createServer((req, res) => {
    const name = decodeURIComponent(new URL(req.url, 'http://x').pathname);
    const cached = name.startsWith('/__file/');
    const file = path.resolve(cached ? name.slice('/__file'.length) : path.join(dist, name === '/' ? 'index.html' : name));
    if (!file.startsWith(path.resolve(cached ? cache : dist) + path.sep) || !existsSync(file)) {
      res.writeHead(404).end();
      return;
    }
    const ext = path.extname(file);
    const headers = { 'Content-Type': MIME[ext] ?? 'application/octet-stream', 'Accept-Ranges': 'bytes', 'Cache-Control': 'no-store' };
    if (!cached && ext === '.js') {
      res.writeHead(200, headers).end(readFileSync(file, 'utf8').replaceAll('muninn-file://local', '/__file'));
      return;
    }
    const { size } = statSync(file);
    const range = /^bytes=(\d+)-(\d*)$/.exec(req.headers.range ?? '');
    const start = range ? Number(range[1]) : 0;
    const end = range && range[2] ? Math.min(size - 1, Number(range[2])) : size - 1;
    res.writeHead(range ? 206 : 200, { ...headers, 'Content-Length': String(end - start + 1), ...(range ? { 'Content-Range': `bytes ${start}-${end}/${size}` } : {}) });
    createReadStream(file, { start, end }).pipe(res);
  });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  return server;
}

/** The .NET server over stdio, one JSON message per line. */
function engine(root, cache, env, onNotification) {
  const child = spawn(process.env.MUNINN_DOTNET ?? 'dotnet', [path.join(root, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll'), '--cache', cache], { stdio: ['pipe', 'pipe', 'ignore'], env });
  const pending = new Map();
  let rest = '';
  child.stdout.setEncoding('utf8');
  child.stdout.on('data', (text) => {
    const lines = (rest + text).split('\n');
    rest = lines.pop();
    for (const line of lines.filter(Boolean)) {
      const m = JSON.parse(line);
      if (m.method && (m.id === undefined || m.id === null)) {
        onNotification({ method: m.method, params: m.params ?? {} });
      } else {
        pending.get(m.id)?.(m);
        pending.delete(m.id);
      }
    }
  });
  const send = (message) => child.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...message }) + '\n');
  return {
    call: (method, params, id) =>
      new Promise((resolve) => {
        pending.set(id, resolve);
        send({ id, method, params });
      }),
    cancel: (id) => send({ method: '$/cancel', params: { id } }),
    stop: () => child.kill(),
  };
}

/** Playwright's own Chromium (the full one: the «headless shell» has no graphics card). */
function chromiumPath() {
  if (process.env.MUNINN_PERF_CHROMIUM) {
    return process.env.MUNINN_PERF_CHROMIUM;
  }
  const base = path.join(os.homedir(), 'Library/Caches/ms-playwright');
  const folder = readdirSync(base).filter((n) => /^chromium-\d+$/.test(n)).sort().at(-1);
  const app = folder && path.join(base, folder, 'chrome-mac-arm64', 'Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing');
  if (!app || !existsSync(app)) {
    throw new Error('no Chromium of Playwright here: give one with MUNINN_PERF_CHROMIUM');
  }
  return app;
}

/** Opens the page of the build in `root` (a repository). Closes everything with `close`. */
export async function launchBridge({ root, cache, project, angle = process.platform === 'darwin' ? 'metal' : 'default' }) {
  const env = { ...process.env, MUNINN_APP_CACHE: cache, MUNINN_LANG: 'es', DOTNET_NOLOGO: '1' };
  let page = null;
  const server = await serve(path.join(root, 'app/dist'), cache);
  const rpc = engine(root, cache, env, (event) => void page?.evaluate((e) => window.__emit?.(e), event).catch(() => undefined));
  const browser = await chromium.launch({ executablePath: chromiumPath(), headless: false, args: ['--headless=new', `--use-angle=${angle}`, '--autoplay-policy=no-user-gesture-required'] });
  page = await browser.newPage({ viewport: { width: 1920, height: 1080 } });
  const main = {
    call: async (method, params, id) => {
      const reply = await rpc.call(method, params, id);
      return reply.error ? { __error: `\u0001muninn-rpc-error:${JSON.stringify(reply.error)}` } : reply.result;
    },
    cancel: (id) => rpc.cancel(id),
    appInfo: () => ({ language: { pref: 'es', locale: 'es', system: 'es' }, version: 'perf', hw: null, home: os.homedir(), cache, firstRun: false, debugHooks: true }),
    pickProject: () => project,
  };
  await page.exposeBinding('__main', (_source, name, args) => main[name](...args));
  await page.addInitScript(() => {
    const ask = async (name, ...args) => {
      const reply = await window.__main(name, args);
      if (reply && reply.__error) {
        throw new Error(reply.__error);
      }
      return reply;
    };
    const listeners = new Set();
    window.__emit = (event) => listeners.forEach((l) => l(event));
    const on = (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    };
    const nothing = async () => null;
    const off = () => () => undefined;
    // what the measures do not use answers «nothing»
    const rest = (known) => new Proxy(known, { get: (o, k) => (k in o ? o[k] : /^on[A-Z]/.test(String(k)) ? off : nothing) });
    window.muninn = rest({
      call: (method, params, id) => ask('call', method, params, id),
      cancel: (id) => void ask('cancel', id),
      onEvent: on,
      appInfo: () => ask('appInfo'),
      pickProject: () => ask('pickProject'),
      debugHooks: true,
      recent: rest({ list: async () => [] }),
      store: rest({}),
      power: rest({}),
      launcher: rest({ status: async () => ({ available: false, installed: false }) }),
      library: rest({ state: async () => ({ downloadable: false, size: null, running: null }) }),
      models: rest({ states: async () => ({ dir: '', packs: [], download: null }) }),
    });
  });
  await page.goto(`http://127.0.0.1:${server.address().port}/`);
  return {
    page,
    version: browser.version(),
    close: async () => {
      await browser.close();
      rpc.stop();
      server.close();
      server.closeAllConnections();
    },
  };
}
