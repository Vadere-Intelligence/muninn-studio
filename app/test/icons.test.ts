// The icons of app/build/icons are the official isotype: exactly what scripts/make-icons.mjs draws from docs/brand/svg.
// 1.1.0 shipped the «M» from before the brand in the AppImage, the launcher and the window, because one PNG was made by hand and left behind.
import { readFileSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { ICON_SIZES } from '../electron/desktopIntegration';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const read = (...rel: string[]): string => readFileSync(path.join(root, ...rel), 'utf8');

interface MakeIcons {
  iconsDir: string;
  LINUX_SIZES: number[];
  iconSvg: (size: number) => string;
  makeIcons: () => Promise<Map<string, Buffer>>;
}
const load = async (): Promise<MakeIcons> => (await import(path.join(root, 'scripts', 'make-icons.mjs'))) as MakeIcons;

describe('app icons', () => {
  it('are up to date with docs/brand/svg (node scripts/make-icons.mjs)', async () => {
    const { makeIcons, iconsDir } = await load();
    const files = await makeIcons();
    const onDisk = [...readdirSync(iconsDir).filter((f) => f !== 'linux'), ...readdirSync(path.join(iconsDir, 'linux')).map((f) => `linux/${f}`)];
    expect(onDisk.sort()).toEqual([...files.keys()].sort());
    for (const [rel, data] of files) {
      expect(readFileSync(path.join(iconsDir, rel)).equals(data), rel).toBe(true);
    }
  });

  it('carry the paths of the brand untouched, simpler when small (brandbook, page 4)', async () => {
    const { iconSvg } = await load();
    const paths = (svg: string): string[] => [...svg.matchAll(/ d="([^"]+)"/g)].map((m) => m[1] ?? '');
    const brand = (name: string): string[] => paths(read('docs', 'brand', 'svg', name));
    for (const [size, file] of [[16, 'icono-micro-oscuro.svg'], [32, 'icono-micro-oscuro.svg'], [40, 'icono-micro-oscuro.svg'], [48, 'icono-medio-oscuro.svg'], [64, 'icono-medio-oscuro.svg'], [128, 'isotipo-oscuro.svg'], [1024, 'isotipo-oscuro.svg']] as const) {
      expect(brand(file).length).toBeGreaterThan(0);
      expect(paths(iconSvg(size))).toEqual(brand(file));
    }
    // the small drawings are the ones the interface shows
    const brandTsx = read('app', 'src', 'components', 'Brand.tsx');
    for (const d of brand('icono-micro-oscuro.svg')) {
      expect(brandTsx).toContain(`'${d}'`);
    }
  });

  it('come in every size the launcher installs', async () => {
    expect((await load()).LINUX_SIZES).toEqual([...ICON_SIZES]);
  });
});
