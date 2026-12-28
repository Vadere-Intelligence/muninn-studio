import { createHash } from 'node:crypto';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { QUERIES, type QueryContext } from '../src/agent/queries';
import { exportPlan } from '../src/lib/covers';
import { renderParams, settingsFor, DEFAULT_CUSTOM } from '../src/lib/exportProfiles';
import type { Project } from '../src/lib/types';

const context: QueryContext = { progress: () => undefined, signal: new AbortController().signal };
const ask = async (name: string, args: Record<string, unknown>, own: Partial<QueryContext> = {}): Promise<unknown> => QUERIES[name]!(args, { ...context, ...own });

const section = (id: string, name: string, clips: number): unknown => ({ id, name, chapters: [], subtitles: [], tracks: { visual: Array.from({ length: clips }, (_, i) => ({ id: `${id}-${i}`, kind: 'photo', source: '/a.jpg', duration: 3 })), audio: [], overlays: [] } });
const film = { name: 'Summer', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [section('f1', 'Beach', 2), section('f2', 'Empty', 0), section('f3', 'Hills', 1)] } as unknown as Project;

describe('what the agent asks the app', () => {
  it('sends the export the window would send', async () => {
    const { params, extension } = (await ask('export.params', { film, profile: 'hq', each: false, hw: true, reframe: 'centre', canSmooth: false })) as { params: unknown[]; extension: string };
    expect(params).toEqual([renderParams(film, '', settingsFor('hq', DEFAULT_CUSTOM), { hw: 'auto', reframe: 'centre', canSmooth: false })]);
    expect(extension).toBe('mp4');
  });

  it('exports each section that has something in it', async () => {
    expect(await ask('export.params', { film, profile: 'small', each: true, hw: false, canSmooth: false })).toMatchObject({ names: ['Beach', 'Hills'], params: [{}, {}] });
  });

  it('answers with the rules of the screens', async () => {
    expect(await ask('covers.exportPlan', { formats: ['cd-front'], pdf: false, png: false })).toEqual({ plan: exportPlan(new Set(['cd-front']), false, false) });
    expect(await ask('covers.sidecar', { film: '/x/Trip.muninn' })).toEqual({ path: '/x/Trip.cover.json' });
    expect(await ask('photobook.pages', { format: 'booklet-cd', min: 5 })).toMatchObject({ min: 8, step: 4, family: 'booklet' });
    expect(await ask('photobook.pages', { format: 'a4-landscape', min: 80 })).toMatchObject({ min: 80, max: 80 });
    await expect(ask('power.request', { action: 'restart' })).rejects.toThrow();
  });
});

describe('the extras', () => {
  const content = Buffer.alloc(100_000, 7);
  const sha256 = createHash('sha256').update(content).digest('hex');
  let folder = '';
  let server: Server;

  beforeAll(async () => {
    server = createServer((_, response) => response.end(content));
    await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve));
  });

  beforeEach(() => {
    folder = mkdtempSync(path.join(tmpdir(), 'muninn-extras-'));
    const url = `http://127.0.0.1:${(server.address() as AddressInfo).port}/`;
    const file = path.join(folder, 'extras.json');
    writeFileSync(file, JSON.stringify({ packs: [{ id: 'beats', files: [{ path: 'beats.onnx', url: `${url}beats`, sha256, size: content.length }], licence: 'MIT', download: 'free' }], library: { file: 'a.zip', url, sha256: null, size: null } }));
    process.env.MUNINN_AGENT_EXTRAS = file;
  });

  afterAll(() => {
    delete process.env.MUNINN_AGENT_EXTRAS;
    server.close();
  });

  afterEach(() => rmSync(folder, { recursive: true, force: true }));

  it('are downloaded with their progress, listed and removed', async () => {
    const done: number[] = [];
    await ask('extras.download', { dir: folder, ids: ['beats'] }, { progress: (p) => done.push((p as { done: number }).done) });
    expect(readFileSync(path.join(folder, 'beats.onnx')).equals(content)).toBe(true);
    expect(done.at(-1)).toBe(content.length);
    expect(await ask('extras.list', { dir: folder })).toMatchObject({ packs: [{ id: 'beats', status: 'installed', toDownload: 0 }], sounds: { downloadable: false } });
    expect(await ask('extras.remove', { dir: folder, id: 'beats' })).toEqual({ freed: content.length });
    expect(existsSync(path.join(folder, 'beats.onnx'))).toBe(false);
  });

  it('are left alone while the app downloads them', async () => {
    writeFileSync(path.join(folder, 'beats.onnx.part'), 'half');
    await expect(ask('extras.download', { dir: folder, ids: ['beats'] })).rejects.toMatchObject({ code: 'download-running' });
    await expect(ask('extras.remove', { dir: folder, id: 'beats' })).rejects.toMatchObject({ code: 'download-running' });
    expect(readFileSync(path.join(folder, 'beats.onnx.part'), 'utf8')).toBe('half');
  });
});
