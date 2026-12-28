import { mkdirSync, mkdtempSync, rmSync, utimesSync, writeFileSync } from 'node:fs';
import https from 'node:https';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi, type MockInstance } from 'vitest';
import { fetchTileBytes } from '../src/map/tileFetch.js';

const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0]);

describe('the tiles of the online map when the agent server draws', () => {
  let cache = '';
  let asked: MockInstance<typeof https.get>;

  beforeEach(() => {
    cache = mkdtempSync(path.join(os.tmpdir(), 'muninn-tiles-'));
    asked = vi.spyOn(https, 'get').mockImplementation(() => {
      throw new Error('asked the internet');
    });
  });

  afterEach(() => {
    vi.unstubAllEnvs();
    asked.mockRestore();
    rmSync(cache, { recursive: true, force: true });
  });

  it('are not asked for without the setting', async () => {
    vi.stubEnv('MUNINN_OFFLINE', '1');
    expect(await fetchTileBytes(3, 1, 1, cache)).toBeNull();
    const old = path.join(cache, '3', '2', '2.png');
    mkdirSync(path.dirname(old), { recursive: true });
    writeFileSync(old, PNG);
    utimesSync(old, 0, 0);
    expect(await fetchTileBytes(3, 2, 2, cache)).toBeNull();
    expect(asked).not.toHaveBeenCalled();
  });

  it('are asked for otherwise', async () => {
    vi.stubEnv('MUNINN_OFFLINE', '');
    await expect(fetchTileBytes(3, 1, 1, cache)).rejects.toThrow('asked the internet');
  });
});
