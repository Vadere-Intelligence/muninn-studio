// npm run app:dev: Vite dev server + Electron pointed at it.
import { createServer } from 'vite';
import { spawn } from 'node:child_process';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildElectron, copyWindowIcon } from './build.mjs';
import { devToolsEnv } from './devTools.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const require = createRequire(import.meta.url);
await buildElectron();
copyWindowIcon();
const server = await createServer({ root, server: { port: 5173, strictPort: false, host: '127.0.0.1' } });
await server.listen();
const url = server.resolvedUrls?.local[0];
const child = spawn(require('electron'), ['--no-sandbox', root], { stdio: 'inherit', env: { ...devToolsEnv(), ...process.env, VITE_DEV_SERVER_URL: url } });
child.on('exit', async (code) => {
  await server.close();
  process.exit(code ?? 0);
});
