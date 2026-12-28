import { spawn, type ChildProcessByStdio } from 'node:child_process';
import type { Readable } from 'node:stream';
import { inputOptions, resolveTool } from './toolPath.js';

/** Sequential RGBA frame reader over an ffmpeg child process (never holds a whole video in memory). */
export class RawVideoStream {
  private proc: ChildProcessByStdio<null, Readable, Readable> | null = null;
  private chunks: Buffer[] = [];
  private buffered = 0;
  private ended = false;
  private failure: Error | null = null;
  private waiter: (() => void) | null = null;
  private nextFrame = 0;
  private last: Buffer | null = null;
  readonly frameBytes: number;

  constructor(
    private readonly file: string,
    private readonly width: number,
    private readonly height: number,
    private readonly fps: { num: number; den: number },
  ) {
    this.frameBytes = width * height * 4;
  }

  private start(fromFrame: number): void {
    this.stop();
    this.chunks = [];
    this.buffered = 0;
    this.ended = false;
    this.failure = null;
    this.nextFrame = fromFrame;
    const seconds = (fromFrame * this.fps.den) / this.fps.num;
    const args = ['-v', 'error', '-nostdin'];
    if (fromFrame > 0) {
      args.push('-ss', seconds.toFixed(6));
    }
    args.push(...inputOptions(this.file), '-i', this.file, '-f', 'rawvideo', '-pix_fmt', 'rgba', '-');
    const proc = spawn(resolveTool('ffmpeg'), args, { stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true });
    this.proc = proc;
    let errText = '';
    proc.stderr.on('data', (d: Buffer) => {
      errText += d.toString();
    });
    // A process that was replaced by a seek must not touch the state of the new one (its late `end` / `close` made a seek read nothing and repeat the old frame).
    proc.stdout.on('data', (d: Buffer) => {
      if (this.proc !== proc) {
        return;
      }
      this.chunks.push(d);
      this.buffered += d.length;
      if (this.buffered > this.frameBytes * 6) {
        proc.stdout.pause();
      }
      this.wake();
    });
    proc.stdout.on('end', () => {
      if (this.proc !== proc) {
        return;
      }
      this.ended = true;
      this.wake();
    });
    proc.on('error', (e) => {
      if (this.proc !== proc) {
        return;
      }
      this.failure = e;
      this.wake();
    });
    proc.on('close', (code) => {
      if (this.proc !== proc) {
        return;
      }
      if (code !== 0 && code !== null && this.proc === proc && errText.trim().length > 0) {
        this.failure = new Error(`ffmpeg decode failed (${this.file}): ${errText.trim().split('\n').slice(-3).join(' | ')}`);
      }
      this.ended = true;
      this.wake();
    });
  }

  private wake(): void {
    const w = this.waiter;
    this.waiter = null;
    w?.();
  }

  private take(): Buffer | null {
    if (this.buffered < this.frameBytes) {
      return null;
    }
    const out = Buffer.allocUnsafe(this.frameBytes);
    let filled = 0;
    while (filled < this.frameBytes) {
      const head = this.chunks[0];
      if (!head) {
        break;
      }
      const need = this.frameBytes - filled;
      if (head.length <= need) {
        head.copy(out, filled);
        filled += head.length;
        this.chunks.shift();
      } else {
        head.copy(out, filled, 0, need);
        this.chunks[0] = head.subarray(need);
        filled += need;
      }
    }
    this.buffered -= this.frameBytes;
    if (this.buffered < this.frameBytes * 3) {
      this.proc?.stdout.resume();
    }
    return out;
  }

  private async readNext(): Promise<Buffer | null> {
    for (;;) {
      if (this.failure) {
        throw this.failure;
      }
      const frame = this.take();
      if (frame) {
        this.nextFrame++;
        return frame;
      }
      if (this.ended) {
        return null;
      }
      await new Promise<void>((resolve) => {
        this.waiter = resolve;
      });
    }
  }

  /** Frame `index` of the clip; holds the last frame if the file is shorter. */
  async frame(index: number): Promise<Buffer> {
    if (!this.proc || index < this.nextFrame - 1 || index > this.nextFrame + 8) {
      this.start(index);
    }
    if (index === this.nextFrame - 1 && this.last) {
      return this.last;
    }
    let frame: Buffer | null = null;
    while (this.nextFrame <= index) {
      frame = await this.readNext();
      if (!frame) {
        break;
      }
      this.last = frame;
    }
    if (frame === null && this.last === null) {
      throw new Error(`No frames decoded from ${this.file}`);
    }
    return this.last as Buffer;
  }

  stop(): void {
    if (this.proc) {
      this.proc.stdout.destroy();
      this.proc.kill('SIGKILL');
      this.proc = null;
    }
  }
}
