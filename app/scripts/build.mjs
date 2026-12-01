// Builds the Electron main process + preload (esbuild) and the UI (Vite) into app/dist-electron and app/dist.
import { build as esbuild } from 'esbuild';
import { build as vite } from 'vite';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

export async function buildElectron() {
  const common = { bundle: true, platform: 'node', format: 'cjs', target: 'node22', external: ['electron'], logLevel: 'warning' };
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/main.ts')], outfile: path.join(root, 'dist-electron/app.cjs') });
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/entry.ts')], outfile: path.join(root, 'dist-electron/main.cjs') });
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/preload.ts')], outfile: path.join(root, 'dist-electron/preload.cjs') });
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  await buildElectron();
  await vite({ root, logLevel: 'info' });
}
