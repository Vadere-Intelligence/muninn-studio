// Builds the Electron main process + preload (esbuild) and the UI (Vite) into app/dist-electron and app/dist.
import { build as esbuild } from 'esbuild';
import { build as vite } from 'vite';
import { copyFileSync, existsSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

export async function buildElectron() {
  const common = { bundle: true, platform: 'node', format: 'cjs', target: 'node22', external: ['electron'], logLevel: 'warning' };
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/main.ts')], outfile: path.join(root, 'dist-electron/app.cjs') });
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/entry.ts')], outfile: path.join(root, 'dist-electron/main.cjs') });
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/preload.ts')], outfile: path.join(root, 'dist-electron/preload.cjs') });
}

/**
 * The window icon: electron/main.ts loads dist/icon.png (dist is what the app packs), and build/icon.png is only read by electron-builder.
 * Without this copy the window and the dock showed Electron's generic icon. Fails the build when the icon is missing.
 */
export function copyWindowIcon(outDir = path.join(root, 'dist')) {
  const target = path.join(outDir, 'icon.png');
  mkdirSync(outDir, { recursive: true });
  copyFileSync(path.join(root, 'build', 'icon.png'), target);
  if (!existsSync(target)) {
    throw new Error(`window icon missing: ${target}`);
  }
  return target;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  await buildElectron();
  await vite({ root, logLevel: 'info' });
  copyWindowIcon();
}
