// Deletes the old e2e runs under out/e2e, keeping the newest one, the generated media (_media) and the `latest` link.
import { existsSync, lstatSync, readdirSync, rmSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const root = process.env.E2E_OUT ?? path.join(os.homedir(), 'projects', 'photostory', 'out', 'e2e');
if (!existsSync(root)) {
  console.log('nothing to clean');
  process.exit(0);
}
const keepMedia = !process.argv.includes('--media');
const runs = readdirSync(root)
  .filter((n) => n !== 'latest' && n !== '_media' && lstatSync(path.join(root, n)).isDirectory())
  .sort();
const newest = runs.at(-1);
for (const r of runs) {
  if (r !== newest) {
    rmSync(path.join(root, r), { recursive: true, force: true });
    console.log(`removed ${r}`);
  }
}
if (!keepMedia) {
  rmSync(path.join(root, '_media'), { recursive: true, force: true });
  console.log('removed _media');
}
console.log(`kept ${newest ?? '(none)'}`);
