import { app } from 'electron';
import { spawn, type ChildProcessWithoutNullStreams } from 'node:child_process';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { tm } from './language';
import { LineReader } from './lines';
import { bundledBinDir, serverExecutable } from './platformPaths';

type Pending = { resolve: (value: unknown) => void; reject: (error: Error) => void };

export class RpcError extends Error {
  constructor(
    message: string,
    readonly code: number,
    readonly data?: unknown,
  ) {
    super(message);
  }
}

/** Talks JSON-RPC 2.0 (one JSON message per line) to the .NET server over stdio. */
export class RpcClient {
  private child: ChildProcessWithoutNullStreams | null = null;
  private readonly reader = new LineReader((line) => this.onLine(line));
  private readonly pending = new Map<number, Pending>();
  private nextId = 1_000_000;
  /** Servers stopped on purpose: their exit is not a crash. */
  private readonly stopped = new WeakSet<ChildProcessWithoutNullStreams>();

  constructor(
    private readonly repoRoot: string,
    private readonly cacheDir: string,
    private readonly onNotification: (method: string, params: Record<string, unknown>) => void,
    /** Extra environment for the server, read every time it starts (so a changed setting reaches it after a restart). */
    private readonly extraEnv: () => Record<string, string> = () => ({}),
  ) {}

  /** Where the packaged app keeps its parts (server, exporter, scripts, fonts); null when running from the repository. */
  static packagedRoot(): string | null {
    return app.isPackaged ? process.resourcesPath : null;
  }

  private serverCommand(): { command: string; args: string[] } {
    const resources = RpcClient.packagedRoot();
    if (resources && !process.env.MUNINN_SERVER_DLL) {
      const exe = serverExecutable(resources, process.platform);
      if (!existsSync(exe)) {
        throw new Error(tm('main.error.engineMissing', { path: exe }));
      }
      return { command: exe, args: ['--cache', this.cacheDir] };
    }
    const dll = process.env.MUNINN_SERVER_DLL ?? path.join(this.repoRoot, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll');
    if (!existsSync(dll)) {
      throw new Error(tm('main.error.engineNotBuilt', { path: dll }));
    }
    return { command: process.env.MUNINN_DOTNET ?? 'dotnet', args: [dll, '--cache', this.cacheDir] };
  }

  /** The language the person has now wins over a MUNINN_LANG left in the environment (the environment only sets the starting one). */
  private languageEnv(): Record<string, string> {
    const lang = this.extraEnv().MUNINN_LANG;
    return lang ? { MUNINN_LANG: lang } : {};
  }

  /** What the server needs to find its sibling parts inside the AppImage. External tools (ffmpeg, models, OpenBDAuth...) still come from the machine. */
  private packagedEnvironment(): Record<string, string> {
    const resources = RpcClient.packagedRoot();
    if (!resources || process.env.MUNINN_SERVER_DLL) {
      return {};
    }
    const defined = (name: string, value: string): Record<string, string> => (process.env[name] ? {} : { [name]: value });
    return {
      ...defined('MUNINN_ROOT', resources),
      ...defined('MUNINN_ELECTRON', process.execPath),
      ...defined('MUNINN_RENDERER_MAIN', path.join(resources, 'renderer', 'dist', 'main.cjs')),
      ...defined('MUNINN_FONT_DIR', path.join(resources, 'fonts')),
      // Binaries the build carries for this OS (ffmpeg, tsMuxeR...): the server's ToolLocator looks here before MUNINN_TOOLS and PATH.
      ...defined('MUNINN_BIN', bundledBinDir(resources, process.platform, process.arch)),
    };
  }

  /** Rejects every call still waiting for an answer. */
  private failAll(error: Error): void {
    const waiting = [...this.pending.values()];
    this.pending.clear();
    for (const p of waiting) {
      p.reject(error);
    }
  }

  /** Starts the engine before anybody asks it for something: it takes about as long to start as the window to load, so the two go at once. */
  warmUp(): void {
    try {
      this.ensureStarted();
    } catch {
      // not there: the first call says why
    }
  }

  private ensureStarted(): ChildProcessWithoutNullStreams {
    if (this.child) {
      return this.child;
    }
    const { command, args } = this.serverCommand();
    // windowsHide: the server is a console program; without it Windows opens a console window next to the app for the whole session.
    const child = spawn(command, args, { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true, env: { ...this.extraEnv(), ...process.env, DOTNET_NOLOGO: '1', ...this.packagedEnvironment(), ...this.languageEnv() } });
    child.stdout.setEncoding('utf8');
    child.stdout.on('data', (chunk: string) => this.reader.push(chunk));
    child.stderr.setEncoding('utf8');
    child.stderr.on('data', (text: string) => {
      process.stderr.write(`[server] ${text}`);
    });
    // The program could not be started at all (missing dotnet, no permission...): every call fails with the reason instead of waiting for ever.
    child.on('error', (e) => {
      this.stopped.add(child);
      if (this.child === child) {
        this.child = null;
      }
      process.stderr.write(`[server] could not start ${command}: ${e.message}\n`);
      this.failAll(new Error(tm('main.error.engineStart', { command, message: e.message })));
    });
    // Writing to a server that has just died: the exit (or error) handler reports it.
    child.stdin.on('error', () => undefined);
    child.on('exit', (code, signal) => {
      if (this.child !== null && this.child !== child) {
        return;
      }
      this.child = null;
      this.reader.clear();
      this.failAll(new Error(tm('main.error.engineStopped', { code: String(code ?? signal) })));
      if (!this.stopped.has(child)) {
        this.onNotification('engine.stopped', { code: code ?? null, signal: signal ?? null });
      }
    });
    this.child = child;
    return child;
  }

  private onLine(line: string): void {
    let message: { id?: number | string | null; method?: string; params?: Record<string, unknown>; result?: unknown; error?: { code: number; message: string; data?: unknown } };
    try {
      message = JSON.parse(line);
    } catch {
      process.stderr.write(`[server] unparseable line: ${line.slice(0, 200)}\n`);
      return;
    }
    if (message.method && (message.id === undefined || message.id === null)) {
      this.onNotification(message.method, message.params ?? {});
      return;
    }
    const id = Number(message.id);
    const pending = this.pending.get(id);
    if (!pending) {
      return;
    }
    this.pending.delete(id);
    if (message.error) {
      pending.reject(new RpcError(message.error.message, message.error.code, message.error.data));
    } else {
      pending.resolve(message.result);
    }
  }

  call(method: string, params: unknown, id?: number): Promise<unknown> {
    let child: ChildProcessWithoutNullStreams;
    try {
      child = this.ensureStarted();
    } catch (e) {
      return Promise.reject(e instanceof Error ? e : new Error(String(e)));
    }
    const callId = id ?? this.nextId++;
    return new Promise((resolve, reject) => {
      this.pending.set(callId, { resolve, reject });
      child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: callId, method, params }) + '\n', (error) => {
        if (error && this.pending.get(callId)?.reject === reject) {
          this.pending.delete(callId);
          reject(new Error(tm('main.error.engineNotRunning', { message: error.message })));
        }
      });
    });
  }

  cancel(id: number): void {
    const child = this.child;
    if (child && child.stdin.writable) {
      child.stdin.write(JSON.stringify({ jsonrpc: '2.0', method: '$/cancel', params: { id } }) + '\n');
    }
  }

  stop(): void {
    const child = this.child;
    this.child = null;
    for (const [, p] of this.pending) {
      p.reject(new Error(tm('main.error.engineRestarted')));
    }
    this.pending.clear();
    if (child) {
      this.stopped.add(child);
      child.stdin.end();
      setTimeout(() => child.kill(), 1500).unref();
    }
  }
}
