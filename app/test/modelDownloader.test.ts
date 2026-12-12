import { createHash } from 'node:crypto';
import { promises as fs } from 'node:fs';
import http from 'node:http';
import type { AddressInfo } from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { downloadPacks, freeBytes, ModelDownloadError, ModelDownloadManager, packStates, resolveInside, SPACE_MARGIN } from '../electron/modelDownloader';
import { freePackIds, isSafeRelativePath, manifestProblems, MODEL_PACKS, resolvePacks, type ModelPack } from '../shared/models';

const sha = (b: Buffer): string => createHash('sha256').update(b).digest('hex');
const big = Buffer.alloc(300_000, 7);
const small = Buffer.from('hello models');

let server: http.Server;
let base = '';
let honourRange = true;
let cutAfter: number | null = null;
let corrupt = false;
const requests: { url: string; range: string | undefined }[] = [];
let dir = '';

beforeAll(async () => {
  server = http.createServer((req, res) => {
    const body = req.url === '/big' ? big : small;
    requests.push({ url: req.url ?? '', range: req.headers.range });
    let start = 0;
    const range = /^bytes=(\d+)-/.exec(req.headers.range ?? '');
    if (range && honourRange) {
      start = Number(range[1]);
      res.writeHead(206, { 'content-range': `bytes ${start}-${body.length - 1}/${body.length}`, 'content-length': body.length - start });
    } else {
      res.writeHead(200, { 'content-length': body.length });
    }
    let out = body.subarray(start);
    if (corrupt) {
      out = Buffer.from(out);
      out[0] = out[0]! ^ 1;
    }
    if (cutAfter !== null) {
      const part = out.subarray(0, cutAfter);
      cutAfter = null;
      res.write(part, () => setTimeout(() => res.destroy(), 50));
      return;
    }
    res.end(out);
  });
  await new Promise<void>((r) => server.listen(0, '127.0.0.1', r));
  base = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
});

afterAll(async () => {
  await new Promise<void>((r) => server.close(() => r()));
});

beforeEach(async () => {
  honourRange = true;
  cutAfter = null;
  corrupt = false;
  requests.length = 0;
  dir = await fs.mkdtemp(path.join(os.tmpdir(), 'muninn-models-'));
});

afterEach(async () => {
  await fs.rm(dir, { recursive: true, force: true });
});

const packs = (): ModelPack[] => [
  { id: 'a', licence: 'MIT', download: 'free', files: [{ path: 'sub/big.bin', url: `${base}/big`, sha256: sha(big), size: big.length }] },
  { id: 'b', licence: 'MIT', download: 'free', requires: ['a'], files: [{ path: 'small.txt', url: `${base}/small`, sha256: sha(small), size: small.length }] },
];

const run = (ids: string[], extra: object = {}): Promise<string[]> => downloadPacks({ dir, ids, packs: packs(), allowHttp: true, progressInterval: 0, ...extra });

describe('model downloader', () => {
  it('downloads a pack with what it needs, checks the hash and leaves no .part behind', async () => {
    const done = await run(['b']);
    expect(done.sort()).toEqual(['a', 'b']);
    expect(await fs.readFile(path.join(dir, 'sub', 'big.bin'))).toEqual(big);
    expect((await fs.readdir(path.join(dir, 'sub'))).filter((n) => n.endsWith('.part'))).toEqual([]);
    expect((await packStates(dir, packs())).map((s) => s.status)).toEqual(['installed', 'installed']);
  });

  it('fetches again a file whose size is wrong and does not count it as installed', async () => {
    await fs.mkdir(path.join(dir, 'sub'), { recursive: true });
    await fs.writeFile(path.join(dir, 'sub', 'big.bin'), big.subarray(0, 1000));
    expect((await packStates(dir, packs()))[0]!.status).not.toBe('installed');
    await run(['a']);
    expect(await fs.readFile(path.join(dir, 'sub', 'big.bin'))).toEqual(big);
    expect((await packStates(dir, packs()))[0]!.status).toBe('installed');
  });

  it('can be cancelled while it re-reads a part to resume', async () => {
    await fs.mkdir(path.join(dir, 'sub'), { recursive: true });
    await fs.writeFile(path.join(dir, 'sub', 'big.bin.part'), big.subarray(0, 200_000));
    const controller = new AbortController();
    let events = 0;
    requests.length = 0;
    // the first event announces the file; the next ones come while the part is re-read: cancel there, before anything is asked of the server
    const onProgress = (): void => {
      events++;
      if (events === 2) {
        controller.abort();
      }
    };
    await expect(run(['a'], { signal: controller.signal, onProgress })).rejects.toMatchObject({ name: expect.stringMatching(/Abort/) });
    expect(requests).toEqual([]);
    expect((await fs.stat(path.join(dir, 'sub', 'big.bin.part'))).size).toBe(200_000);
  });

  it('skips files that are already there', async () => {
    await run(['a']);
    requests.length = 0;
    await run(['a']);
    expect(requests).toEqual([]);
  });

  it('resumes an interrupted download with a Range request', async () => {
    cutAfter = 100_000;
    await expect(run(['a'])).rejects.toMatchObject({ code: 'network' });
    expect((await fs.stat(path.join(dir, 'sub', 'big.bin.part'))).size).toBe(100_000);
    requests.length = 0;
    await run(['a']);
    expect(requests[0]?.range).toBe('bytes=100000-');
    expect(await fs.readFile(path.join(dir, 'sub', 'big.bin'))).toEqual(big);
  });

  it('starts again from zero when the server ignores Range', async () => {
    cutAfter = 50_000;
    await expect(run(['a'])).rejects.toBeInstanceOf(ModelDownloadError);
    honourRange = false;
    await run(['a']);
    expect(await fs.readFile(path.join(dir, 'sub', 'big.bin'))).toEqual(big);
  });

  it('deletes a file whose hash does not match and reports it', async () => {
    corrupt = true;
    await expect(run(['a'])).rejects.toMatchObject({ code: 'sha-mismatch', file: 'sub/big.bin' });
    await expect(fs.stat(path.join(dir, 'sub', 'big.bin'))).rejects.toThrow();
    await expect(fs.stat(path.join(dir, 'sub', 'big.bin.part'))).rejects.toThrow();
  });

  it('refuses a server that sends more than the manifest says', async () => {
    const wrong = packs();
    wrong[0]!.files[0]!.size = 1000;
    await expect(downloadPacks({ dir, ids: ['a'], packs: wrong, allowHttp: true })).rejects.toMatchObject({ code: 'size' });
    await expect(fs.stat(path.join(dir, 'sub', 'big.bin'))).rejects.toThrow();
  });

  it('stops when cancelled, keeps the .part, and a later try carries on', async () => {
    const controller = new AbortController();
    await expect(run(['a'], { signal: controller.signal, onProgress: () => controller.abort() })).rejects.toMatchObject({ name: expect.stringMatching(/Abort/) });
    await expect(fs.stat(path.join(dir, 'sub', 'big.bin'))).rejects.toThrow();
    await run(['a']);
    expect(await fs.readFile(path.join(dir, 'sub', 'big.bin'))).toEqual(big);
  });

  it('reports progress up to the total', async () => {
    const seen: number[] = [];
    let total = 0;
    await run(['a'], { onProgress: (p: { overallDone: number; overallTotal: number }) => { seen.push(p.overallDone); total = p.overallTotal; } });
    expect(total).toBe(big.length);
    expect(seen.at(-1)).toBe(big.length);
  });

  it('only accepts https addresses by default', async () => {
    await expect(downloadPacks({ dir, ids: ['a'], packs: packs() })).rejects.toMatchObject({ code: 'unsafe-url' });
  });

  it('ignores unknown ids', async () => {
    expect(await run(['nope'])).toEqual([]);
    expect(resolvePacks(['nope'])).toEqual([]);
  });

  it('refuses to start when the disk has not got room for what is left, and fetches nothing', async () => {
    const needed = big.length + small.length;
    await expect(run(['b'], { freeSpace: async () => needed + SPACE_MARGIN - 1 })).rejects.toMatchObject({
      code: 'disk-full',
      file: 'sub/big.bin',
      space: { needBytes: needed + SPACE_MARGIN, freeBytes: needed + SPACE_MARGIN - 1 },
    });
    expect(requests).toEqual([]);
    // only what is still missing counts: a resumable part needs no room again
    await fs.mkdir(path.join(dir, 'sub'), { recursive: true });
    await fs.writeFile(path.join(dir, 'sub', 'big.bin.part'), big.subarray(0, 100_000));
    expect((await run(['b'], { freeSpace: async () => needed - 100_000 + SPACE_MARGIN })).sort()).toEqual(['a', 'b']);
    // a system that cannot say how much room there is does not block the download
    await fs.rm(path.join(dir, 'small.txt'));
    expect(await run(['b'], { freeSpace: async () => null })).toContain('b');
  });

  it('reads the free room of the models disk', async () => {
    expect(await freeBytes(dir)).toBeGreaterThan(0);
    expect(await freeBytes(path.join(dir, 'missing', 'deeper'))).toBeNull();
  });
});

describe('path validation', () => {
  it('keeps every destination inside the models folder', () => {
    for (const bad of ['../x', 'a/../../x', '/etc/passwd', 'C:\\x', 'a\\b', '', 'a//b', './a', 'a/.', 'a\0b']) {
      expect(isSafeRelativePath(bad), bad).toBe(false);
      expect(() => resolveInside('/tmp/models', bad), bad).toThrow(ModelDownloadError);
    }
    expect(resolveInside('/tmp/models', 'florence2/vocab.json')).toBe(path.resolve('/tmp/models', 'florence2', 'vocab.json'));
  });

  it('refuses a manifest entry that would escape', async () => {
    const evil: ModelPack[] = [{ id: 'e', licence: 'x', download: 'free', files: [{ path: '../evil', url: `${base}/small`, sha256: sha(small), size: small.length }] }];
    await expect(downloadPacks({ dir, ids: ['e'], packs: evil, allowHttp: true })).rejects.toMatchObject({ code: 'unsafe-path' });
  });
});

describe('bundled manifest', () => {
  it('is well formed: https, pinned to a commit, hashes and sizes everywhere', () => {
    expect(manifestProblems()).toEqual([]);
  });

  it('puts the separately licensed pack outside «Download all»', () => {
    expect(freePackIds()).not.toContain('erase-hq');
    expect(MODEL_PACKS.find((p) => p.id === 'erase-hq')?.download).toBe('separate');
  });

  it('hosts the models Muninn exports itself as assets of the models-1 release, free and pinned by SHA-256', () => {
    for (const id of ['photos', 'beats', 'upscale', 'restore', 'colorize', 'style']) {
      const pack = MODEL_PACKS.find((p) => p.id === id);
      expect(pack?.download).toBe('free');
      expect(freePackIds()).toContain(id);
      for (const f of pack?.files ?? []) {
        expect(f.url).toBe(`https://github.com/Vadere-Intelligence/muninn-studio/releases/download/models-1/${f.path}`);
        expect(f.sha256).toMatch(/^[0-9a-f]{64}$/);
        expect(f.size).toBeGreaterThan(0);
      }
    }
  });

  it('gives every downloadable file https, a SHA-256 and a size', () => {
    for (const pack of MODEL_PACKS) {
      expect(pack.download).not.toBe('none');
      for (const f of pack.files) {
        expect(f.url?.startsWith('https://')).toBe(true);
        expect(f.sha256).toMatch(/^[0-9a-f]{64}$/);
        expect(Number.isInteger(f.size) && f.size > 0).toBe(true);
      }
    }
  });
});

describe('download manager', () => {
  const sent: { channel: string; payload: unknown }[] = [];
  const make = (extra: object = {}): ModelDownloadManager =>
    new ModelDownloadManager({ getDir: async () => dir, send: (channel, payload) => sent.push({ channel, payload }), packs: packs(), allowHttp: true, progressInterval: 0, ...extra });

  it('reports what is running and its progress, so a page opened meanwhile can pick it up, and refuses a second start with «busy»', async () => {
    sent.length = 0;
    let seen: ReturnType<ModelDownloadManager['current']> = null;
    let second: unknown = null;
    const manager: ModelDownloadManager = make({
      // looked at from inside the first progress report, while the download is still running
      send: (channel: string, payload: unknown) => {
        sent.push({ channel, payload });
        if (channel === 'models:progress' && !seen?.progress) {
          seen = manager.current();
          void manager.start(['a']).then((r) => (second = r));
        }
      },
    });
    expect(manager.current()).toBeNull();
    expect(await manager.start(['a'])).toEqual({ ok: true });
    expect(seen).toMatchObject({ ids: ['a'] });
    expect(second).toMatchObject({ ok: false, code: 'busy' });
    expect(manager.current()).toBeNull();
    expect(sent.at(-1)).toEqual({ channel: 'models:finished', payload: { ok: true } });
  });

  it('cancels a running download and says so', async () => {
    sent.length = 0;
    const manager = make();
    const run = manager.start(['a']);
    for (let i = 0; i < 200 && !manager.current(); i++) {
      await new Promise((r) => setTimeout(r, 5));
    }
    manager.cancel();
    expect(await run).toEqual({ ok: false, cancelled: true });
    expect(manager.current()).toBeNull();
    expect(sent.at(-1)?.payload).toEqual({ ok: false, cancelled: true });
  });

  it('says how much room a download needs when the disk is too full', async () => {
    sent.length = 0;
    const result = await make({ freeSpace: async () => 1000 }).start(['a']);
    expect(result).toEqual({ ok: false, cancelled: false, code: 'disk-full', file: 'sub/big.bin', needBytes: big.length + SPACE_MARGIN, freeBytes: 1000 });
    expect(sent.at(-1)).toEqual({ channel: 'models:finished', payload: result });
  });

  it('refuses ids that are not in the manifest', async () => {
    expect(await make().start(['nope'])).toMatchObject({ code: 'invalid' });
    expect(await make().start('a')).toMatchObject({ code: 'invalid' });
  });
});
