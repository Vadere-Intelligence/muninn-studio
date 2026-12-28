// Builds the Electron main process + preload (esbuild) and the UI (Vite) into app/dist-electron and app/dist.
import { build as esbuild } from 'esbuild';
import { build as vite } from 'vite';
import { cpSync, existsSync, rmSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

export async function buildElectron() {
  const common = { bundle: true, platform: 'node', format: 'cjs', target: 'node22', external: ['electron'], logLevel: 'warning' };
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/main.ts')], outfile: path.join(root, 'dist-electron/app.cjs') });
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/entry.ts')], outfile: path.join(root, 'dist-electron/main.cjs') });
  await esbuild({ ...common, entryPoints: [path.join(root, 'electron/preload.ts')], outfile: path.join(root, 'dist-electron/preload.cjs') });
  await buildAgentRules();
}

/** The editing rules for the agent server (`src/agent/host.ts`), as one file that plain Node, or Electron as Node, runs. */
export async function buildAgentRules(outfile = path.join(root, 'dist-electron/agent-rules.cjs')) {
  await esbuild({
    entryPoints: [path.join(root, 'src/agent/host.ts')],
    outfile,
    bundle: true,
    platform: 'node',
    format: 'cjs',
    target: 'node22',
    alias: { '@': path.join(root, 'src'), '@shared': path.join(root, 'shared') },
    define: { 'process.env.NODE_ENV': '"production"' },
    logLevel: 'warning',
  });
  return outfile;
}

/**
 * The icons of the window and of the launcher: electron/main.ts loads them from dist/icons (dist is what the app packs), and build/icons is only
 * read by electron-builder. Without this copy the window and the dock showed Electron's generic icon. Fails the build when they are missing.
 */
export function copyIcons(outDir = path.join(root, 'dist')) {
  const target = path.join(outDir, 'icons');
  rmSync(target, { recursive: true, force: true });
  cpSync(path.join(root, 'build', 'icons', 'linux'), target, { recursive: true });
  if (!existsSync(path.join(target, '512x512.png'))) {
    throw new Error(`window icon missing: ${target}`);
  }
  return target;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  await buildElectron();
  await vite({ root, logLevel: 'info' });
  copyIcons();
}
