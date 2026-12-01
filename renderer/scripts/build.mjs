// Bundles the Electron main process and the export page into renderer/dist.
import { build } from 'esbuild';
import { copyFileSync, mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'dist');
mkdirSync(dist, { recursive: true });

const common = { bundle: true, platform: 'node', format: 'cjs', target: 'node22', sourcemap: false, logLevel: 'info' };
await build({ ...common, entryPoints: [path.join(root, 'src/host/main.ts')], outfile: path.join(dist, 'main.cjs'), external: ['electron'] });
await build({ ...common, entryPoints: [path.join(root, 'src/host/page.ts')], outfile: path.join(dist, 'page.js'), external: ['electron'] });
copyFileSync(path.join(root, 'src/host/index.html'), path.join(dist, 'index.html'));
