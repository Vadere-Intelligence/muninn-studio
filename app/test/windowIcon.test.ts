// The window icon: electron/main.ts shows dist/icon.png, which only exists because scripts/build.mjs copies build/icon.png there
// (1.0.1 shipped without it and the AppImage window had Electron's generic icon).
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

const app = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

describe('window icon', () => {
  it('main.ts loads it from dist/icon.png, which the package carries', async () => {
    const main = readFileSync(path.join(app, 'electron', 'main.ts'), 'utf8');
    expect(main).toContain("path.join(__dirname, '..', 'dist', 'icon.png')");
    expect(main).not.toMatch(/icon: path\.join\(/);
    const builder = (await import(path.join(app, 'electron-builder.config.cjs'))).default as { files: string[]; linux: { icon: string; syncDesktopName: boolean } };
    expect(builder.files).toContain('dist/**/*');
    expect(builder.linux.syncDesktopName).toBe(true);
    expect(readFileSync(builder.linux.icon).subarray(1, 4).toString()).toBe('PNG');
  });

  it('the build copies a real PNG there', async () => {
    const { copyWindowIcon } = (await import(path.join(app, 'scripts', 'build.mjs'))) as { copyWindowIcon: (dir: string) => string };
    const dir = mkdtempSync(path.join(os.tmpdir(), 'muninn-icon-'));
    try {
      const file = copyWindowIcon(dir);
      expect(file).toBe(path.join(dir, 'icon.png'));
      const png = readFileSync(file);
      expect(png.subarray(1, 4).toString()).toBe('PNG');
      // 512 x 512: big enough for the hicolor launcher icon too.
      expect(png.readUInt32BE(16)).toBe(512);
      expect(png.readUInt32BE(20)).toBe(512);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('package.json names the launcher, so the window matches it', () => {
    const pkg = JSON.parse(readFileSync(path.join(app, 'package.json'), 'utf8')) as { desktopName?: string };
    expect(pkg.desktopName).toBe('muninn.desktop');
  });
});
