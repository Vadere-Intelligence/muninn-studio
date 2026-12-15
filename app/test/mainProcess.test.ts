import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { inOrder, stillThere, writeJson } from '../electron/files';
import { LineReader } from '../electron/lines';

let dir: string;
beforeEach(() => {
  dir = mkdtempSync(path.join(os.tmpdir(), 'muninn-main-'));
});
afterEach(() => rmSync(dir, { recursive: true, force: true }));

describe('the lines of the engine', () => {
  const read = (...chunks: string[]): string[] => {
    const lines: string[] = [];
    const reader = new LineReader((l) => lines.push(l));
    chunks.forEach((c) => reader.push(c));
    return lines;
  };

  it('come out whole, however the pipe cuts them', () => {
    expect(read('{"a":1}\n{"b"', ':2}\n', '\n{"c":3}\n{"d"')).toEqual(['{"a":1}', '{"b":2}', '{"c":3}']);
    expect(read('a', 'b', 'c', '\nd\r\n')).toEqual(['abc', 'd']);
  });

  it('half a line of an engine that stopped never joins the first line of the next one', () => {
    const lines: string[] = [];
    const reader = new LineReader((l) => lines.push(l));
    reader.push('{"half":');
    reader.clear();
    reader.push('{"whole":1}\n');
    expect(lines).toEqual(['{"whole":1}']);
  });

  it('a long answer costs what it weighs: each piece is searched once', () => {
    let searched = 0;
    const piece = 'x'.repeat(1000);
    const original = String.prototype.indexOf;
    String.prototype.indexOf = function (this: string, ...args: [string, number?]) {
      searched += this.length;
      return original.apply(this, args);
    };
    try {
      const reader = new LineReader(() => undefined);
      for (let i = 0; i < 500; i++) {
        reader.push(piece);
      }
      reader.push('\n');
    } finally {
      String.prototype.indexOf = original;
    }
    // looking through everything again with every piece would be 125 million characters
    expect(searched).toBeLessThan(1_000_000);
  });
});

describe('files without waiting for the disk', () => {
  it('a file that is there, one that is not, and a disk that does not answer', async () => {
    const file = path.join(dir, 'a');
    writeFileSync(file, 'x');
    expect(await stillThere(file)).toBe(true);
    expect(await stillThere(path.join(dir, 'gone'))).toBe(false);
    // a film on a sleeping network drive stays in the recent list
    expect(await stillThere('/net/film.muninn', 20, () => new Promise(() => undefined))).toBe(true);
  });

  it('two changes of the same file at once: the second starts from what the first one wrote', async () => {
    const file = path.join(dir, 'sub', 'recent.json');
    const change = inOrder();
    const add = (name: string): Promise<void> =>
      change(async () => {
        let list: string[] = [];
        try {
          list = JSON.parse(readFileSync(file, 'utf8')) as string[];
        } catch {
          // the first one
        }
        await writeJson(file, [name, ...list]);
      });
    await Promise.all([add('a'), add('b'), change(() => Promise.reject(new Error('no'))).catch(() => undefined), add('c')]);
    expect(JSON.parse(readFileSync(file, 'utf8'))).toEqual(['c', 'b', 'a']);
  });
});
