import { describe, expect, it } from 'vitest';
import { existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import type { ModelPack } from '../shared/models';
import { freeSpace, removePack } from '../electron/modelRemoval';

const packs: ModelPack[] = [
  { id: 'faces', licence: 'MIT', download: 'free', files: [{ path: 'yunet.onnx', url: null, sha256: null, size: 3 }] },
  { id: 'restore', licence: 'MIT', download: 'free', requires: ['faces'], files: [{ path: 'gfpgan.onnx', url: null, sha256: null, size: 5 }, { path: 'shared.json', url: null, sha256: null, size: 2 }] },
  { id: 'other', licence: 'MIT', download: 'free', files: [{ path: 'shared.json', url: null, sha256: null, size: 2 }, { path: 'sub/model.onnx', url: null, sha256: null, size: 4 }] },
];

function folder(): string {
  const dir = mkdtempSync(path.join(tmpdir(), 'models-remove-'));
  writeFileSync(path.join(dir, 'yunet.onnx'), 'abc');
  writeFileSync(path.join(dir, 'gfpgan.onnx.part'), 'abcde');
  writeFileSync(path.join(dir, 'shared.json'), 'ab');
  mkdirSync(path.join(dir, 'sub'));
  writeFileSync(path.join(dir, 'sub', 'model.onnx'), 'abcd');
  return dir;
}

describe('removing an extra', () => {
  it('deletes its own files and a stopped download, never a file another pack uses', async () => {
    const dir = folder();
    try {
      const r = await removePack(dir, 'restore', packs);
      expect(r).toEqual({ ok: true, freed: 5 });
      expect(existsSync(path.join(dir, 'gfpgan.onnx.part'))).toBe(false);
      expect(existsSync(path.join(dir, 'shared.json'))).toBe(true);
      expect(existsSync(path.join(dir, 'yunet.onnx')), 'the pack it needs stays').toBe(true);
      expect(await removePack(dir, 'other', packs)).toEqual({ ok: true, freed: 4 });
      expect(existsSync(path.join(dir, 'sub', 'model.onnx'))).toBe(false);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('refuses an id that is not in the list', async () => {
    const dir = folder();
    try {
      expect(await removePack(dir, '../yunet', packs)).toEqual({ ok: false, freed: 0, code: 'unknown' });
      expect(existsSync(path.join(dir, 'yunet.onnx'))).toBe(true);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('tells the free space of the folder', async () => {
    expect(await freeSpace(tmpdir())).toBeGreaterThan(0);
    expect(await freeSpace(path.join(tmpdir(), 'no-such-folder-for-muninn'))).toBeNull();
  });
});
