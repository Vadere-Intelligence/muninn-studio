import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..', '..');
const require = createRequire(import.meta.url);

describe('installers', () => {
  it('ship every folder scripts/dist.mjs stages (tools/stitch was staged but left out)', () => {
    const config = require(path.join(root, 'app', 'electron-builder.config.cjs')) as { extraResources: { from: string; to: string }[] };
    const stage = path.join(root, 'out', 'dist', 'stage');
    const shipped = new Set(config.extraResources.filter((r) => r.from.startsWith(stage)).map((r) => path.relative(stage, r.from).split(path.sep)[0]));
    const script = readFileSync(path.join(root, 'scripts', 'dist.mjs'), 'utf8');
    const staged = new Set([...script.matchAll(/path\.join\(stage, '([^']+)'/g)].map((m) => m[1] as string));
    expect(staged.size).toBeGreaterThan(3);
    for (const folder of staged) {
      expect(shipped, `stage/${folder}`).toContain(folder);
    }
    expect(config.extraResources).toContainEqual({ from: path.join(stage, 'tools'), to: 'tools' });
  });
});
