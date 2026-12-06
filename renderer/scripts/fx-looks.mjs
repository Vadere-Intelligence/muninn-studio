// Writes the looks.json for renderer/scripts/look-sheet.mjs with every image effect:
//   node renderer/scripts/fx-looks.mjs > looks.json
import { build } from 'esbuild';
import os from 'node:os';
import path from 'node:path';
import { mkdirSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const work = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work');
mkdirSync(work, { recursive: true });
const bundle = path.join(work, `fx-${process.pid}.mjs`);
await build({ entryPoints: [path.join(here, '..', 'src', 'effects.ts')], outfile: bundle, bundle: true, format: 'esm', platform: 'node', logLevel: 'silent' });
const { FX_LIST } = await import(bundle);
rmSync(bundle, { force: true });
console.log(JSON.stringify([{ label: 'Original', look: null }, ...FX_LIST.map((f) => ({ label: f.label, look: { fx: f.id, fxAmount: f.amount } }))]));
