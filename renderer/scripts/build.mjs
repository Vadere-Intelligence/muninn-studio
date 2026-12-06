// Bundles the Electron main process and the export page into renderer/dist.
import { build } from 'esbuild';
import { copyFileSync, existsSync, mkdirSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'dist');
mkdirSync(dist, { recursive: true });

const common = { bundle: true, platform: 'node', format: 'cjs', target: 'node22', sourcemap: false, logLevel: 'info' };
await build({ ...common, entryPoints: [path.join(root, 'src/host/main.ts')], outfile: path.join(dist, 'main.cjs'), external: ['electron'] });
await build({ ...common, entryPoints: [path.join(root, 'src/host/page.ts')], outfile: path.join(dist, 'page.js'), external: ['electron'] });
copyFileSync(path.join(root, 'src/host/index.html'), path.join(dist, 'index.html'));

// The text fonts travel with the exporter (no dependency on what the system has installed): every file of renderer/fonts, with its CSS,
// the list of fonts and their licence texts (LICENSES.md, OFL-1.1-text.txt, Apache-2.0-text.txt).
mkdirSync(path.join(dist, 'fonts'), { recursive: true });
const fontsDir = path.join(root, 'fonts');
if (!existsSync(path.join(fontsDir, 'fonts.css'))) {
  throw new Error('renderer/fonts/fonts.css is missing.');
}
for (const file of readdirSync(fontsDir)) {
  if (file.endsWith('.woff2') || file.endsWith('.css') || file.endsWith('.md') || file.endsWith('.txt')) {
    copyFileSync(path.join(fontsDir, file), path.join(dist, 'fonts', file));
  }
}
