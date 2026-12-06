import { readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const folders = ['src', 'app/src', 'app/electron', 'app/shared', 'renderer/src'];
const skip = new Set(['node_modules', 'bin', 'obj', 'dist']);

function* files(dir: string): Generator<string> {
  let entries: string[];
  try {
    entries = readdirSync(dir);
  } catch {
    return;
  }
  for (const name of entries) {
    if (skip.has(name)) {
      continue;
    }
    const full = path.join(dir, name);
    if (statSync(full).isDirectory()) {
      yield* files(full);
    } else {
      yield full;
    }
  }
}

describe('shipped code does not name the developer tools folder', () => {
  it('has no "photostory-tools" in src, app and renderer sources', () => {
    const found: string[] = [];
    for (const folder of folders) {
      for (const file of files(path.join(repo, folder))) {
        if (readFileSync(file).includes('photostory-tools')) {
          found.push(path.relative(repo, file));
        }
      }
    }
    expect(found).toEqual([]);
  });
});
