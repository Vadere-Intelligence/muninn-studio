// Bundles the Electron main process and the export page into renderer/dist.
import { build } from 'esbuild';
import { copyFileSync, existsSync, mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'dist');
mkdirSync(dist, { recursive: true });

const common = { bundle: true, platform: 'node', format: 'cjs', target: 'node22', sourcemap: false, logLevel: 'info' };
await build({ ...common, entryPoints: [path.join(root, 'src/host/main.ts')], outfile: path.join(dist, 'main.cjs'), external: ['electron'] });
await build({ ...common, entryPoints: [path.join(root, 'src/host/page.ts')], outfile: path.join(dist, 'page.js'), external: ['electron'] });
copyFileSync(path.join(root, 'src/host/index.html'), path.join(dist, 'index.html'));

// The text font of the opening slide and chapter cards travels with the exporter (no dependency on what the system has installed).
const fontFile = 'plus-jakarta-sans-latin-wght-normal.woff2';
const fontSource = [path.join(root, 'node_modules', '@fontsource-variable', 'plus-jakarta-sans', 'files', fontFile), path.join(root, '..', 'node_modules', '@fontsource-variable', 'plus-jakarta-sans', 'files', fontFile)].find(existsSync);
if (!fontSource) {
  throw new Error('Run npm install: @fontsource-variable/plus-jakarta-sans is missing.');
}
mkdirSync(path.join(dist, 'fonts'), { recursive: true });
copyFileSync(fontSource, path.join(dist, 'fonts', fontFile));
