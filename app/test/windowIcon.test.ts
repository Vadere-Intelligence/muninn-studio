// The window icon: electron/main.ts shows dist/icons/512x512.png, which only exists because scripts/build.mjs copies build/icons/linux there
// (1.0.1 shipped without it and the AppImage window had Electron's generic icon).
import { mkdtempSync, readFileSync, readdirSync, rmSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { ICON_SIZES } from '../electron/desktopIntegration';

const app = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

describe('window icon', () => {
  it('main.ts loads it from dist/icons, which the package carries', async () => {
    const main = readFileSync(path.join(app, 'electron', 'main.ts'), 'utf8');
    expect(main).toContain("path.join(__dirname, '..', 'dist', 'icons', `${size}x${size}.png`)");
    expect(main).not.toMatch(/icon: path\.join\(/);
    const builder = (await import(path.join(app, 'electron-builder.config.cjs'))).default as { files: string[]; linux: { icon: string; syncDesktopName: boolean } };
    expect(builder.files).toContain('dist/**/*');
    expect(builder.linux.syncDesktopName).toBe(true);
    expect(readdirSync(builder.linux.icon)).toContain('512x512.png');
  });

  it('the build copies a real PNG of every size there', async () => {
    const { copyIcons } = (await import(path.join(app, 'scripts', 'build.mjs'))) as { copyIcons: (dir: string) => string };
    const dir = mkdtempSync(path.join(os.tmpdir(), 'muninn-icon-'));
    try {
      const icons = copyIcons(dir);
      expect(icons).toBe(path.join(dir, 'icons'));
      for (const size of ICON_SIZES) {
        const png = readFileSync(path.join(icons, `${size}x${size}.png`));
        expect(png.subarray(1, 4).toString()).toBe('PNG');
        expect(png.readUInt32BE(16)).toBe(size);
        expect(png.readUInt32BE(20)).toBe(size);
      }
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('dev.mjs only imports what build.mjs exports', async () => {
    const build = (await import(path.join(app, 'scripts', 'build.mjs'))) as Record<string, unknown>;
    const names = readFileSync(path.join(app, 'scripts', 'dev.mjs'), 'utf8').match(/import \{([^}]+)\} from '\.\/build\.mjs'/)?.[1]?.split(',').map((n) => n.trim()) ?? [];
    expect(names).toContain('copyIcons');
    for (const name of names) {
      expect(build[name], name).toBeTypeOf('function');
    }
  });

  it('package.json names the launcher, so the window matches it', () => {
    const pkg = JSON.parse(readFileSync(path.join(app, 'package.json'), 'utf8')) as { desktopName?: string };
    expect(pkg.desktopName).toBe('muninn.desktop');
  });
});
