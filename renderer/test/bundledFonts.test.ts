// The bundled text fonts: every family has its Latin Extended faces, every file and licence is there, and the fallback stack starts with a bundled font.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { FONT_CATALOG } from '../src/fonts.js';
import { FALLBACK_FONTS } from '../src/text.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

describe('bundled fonts', () => {
  it('falls back to the bundled font first, so a missing letter looks the same on every computer', () => {
    expect(FALLBACK_FONTS.startsWith('"Plus Jakarta Sans"')).toBe(true);
  });

  const css = readFileSync(path.join(root, 'fonts', 'fonts.css'), 'utf8');
  const faces = css.match(/@font-face \{[^}]*\}/g) ?? [];

  it('has Latin and Latin Extended faces for every family of the catalogue', () => {
    for (const { family } of FONT_CATALOG) {
      const own = faces.filter((f) => f.includes(`font-family: '${family}'`));
      expect(own.some((f) => f.includes('unicode-range: U+0000-00FF')), family).toBe(true);
      expect(own.some((f) => f.includes('unicode-range: U+0100-02BA')), family).toBe(true);
    }
  });

  it('gives every face a unicode-range and a file that exists', () => {
    expect(faces.length).toBeGreaterThan(20);
    for (const f of faces) {
      const file = /url\('\.\/([^']+)'\)/.exec(f)?.[1] ?? '';
      expect(existsSync(path.join(root, 'fonts', file)), file).toBe(true);
      expect(f, file).toMatch(/unicode-range: U\+/);
    }
  });

  it('names the licence of every font family it ships', () => {
    const licences = readFileSync(path.join(root, 'fonts', 'LICENSES.md'), 'utf8');
    const names = [...css.matchAll(/url\('\.\/([a-z-]+?)-(latin|vietnamese)/g)].map((m) => m[1] as string);
    for (const name of new Set(names)) {
      expect(licences, name).toMatch(new RegExp(`fontsource(-variable)?/${name}\\b`));
    }
  });
});
