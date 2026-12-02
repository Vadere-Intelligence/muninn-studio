import { app } from 'electron';
import { spawn, type ChildProcessWithoutNullStreams } from 'node:child_process';
import { existsSync } from 'node:fs';
import path from 'node:path';

type Pending = { resolve: (value: unknown) => void; reject: (error: Error) => void };

export class RpcError extends Error {
  constructor(
    message: string,
    readonly code: number,
  ) {
    super(message);
  }
}

/** Talks JSON-RPC 2.0 (one JSON message per line) to the .NET server over stdio. */
export class RpcClient {
  private child: ChildProcessWithoutNullStreams | null = null;
  private buffer = '';
  private readonly pending = new Map<number, Pending>();
  private nextId = 1_000_000;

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
      const exe = path.join(resources, 'server', 'muninn-server');
      if (!existsSync(exe)) {
        throw new Error(`The .NET server is missing from the app (${exe}).`);
      }
      return { command: exe, args: ['--cache', this.cacheDir] };
    }
    const dll = process.env.MUNINN_SERVER_DLL ?? path.join(this.repoRoot, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll');
    if (!existsSync(dll)) {
      throw new Error(`The .NET server is not built (${dll}). Run: dotnet build src/Muninn.Server -c Release`);
    }
    return { command: process.env.MUNINN_DOTNET ?? 'dotnet', args: [dll, '--cache', this.cacheDir] };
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
    };
  }

  private ensureStarted(): ChildProcessWithoutNullStreams {
    if (this.child) {
      return this.child;
    }
    const { command, args } = this.serverCommand();
    const child = spawn(command, args, { stdio: ['pipe', 'pipe', 'pipe'], env: { ...this.extraEnv(), ...process.env, DOTNET_NOLOGO: '1', ...this.packagedEnvironment() } });
    child.stdout.setEncoding('utf8');
    child.stdout.on('data', (chunk: string) => this.onData(chunk));
    child.stderr.setEncoding('utf8');
    child.stderr.on('data', (text: string) => {
      process.stderr.write(`[server] ${text}`);
    });
    child.on('exit', (code) => {
      if (this.child !== null && this.child !== child) {
        // An old server that was stopped on purpose: a newer one is already running.
        return;
      }
      this.child = null;
      for (const [, p] of this.pending) {
        p.reject(new Error(`The server stopped (code ${String(code)}).`));
      }
      this.pending.clear();
    });
    this.child = child;
    return child;
  }

  private onData(chunk: string): void {
    this.buffer += chunk;
    let index: number;
    while ((index = this.buffer.indexOf('\n')) >= 0) {
      const line = this.buffer.slice(0, index).trim();
      this.buffer = this.buffer.slice(index + 1);
      if (line) {
        this.onLine(line);
      }
    }
  }

  private onLine(line: string): void {
    let message: { id?: number | string | null; method?: string; params?: Record<string, unknown>; result?: unknown; error?: { code: number; message: string } };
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
      pending.reject(new RpcError(message.error.message, message.error.code));
    } else {
      pending.resolve(message.result);
    }
  }

  call(method: string, params: unknown, id?: number): Promise<unknown> {
    const child = this.ensureStarted();
    const callId = id ?? this.nextId++;
    return new Promise((resolve, reject) => {
      this.pending.set(callId, { resolve, reject });
      child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: callId, method, params }) + '\n');
    });
  }

  cancel(id: number): void {
    this.child?.stdin.write(JSON.stringify({ jsonrpc: '2.0', method: '$/cancel', params: { id } }) + '\n');
  }

  stop(): void {
    const child = this.child;
    this.child = null;
    for (const [, p] of this.pending) {
      p.reject(new Error('The server stopped (restarted).'));
    }
    this.pending.clear();
    if (child) {
      child.stdin.end();
      setTimeout(() => child.kill(), 1500).unref();
    }
  }
}
