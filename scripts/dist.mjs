// Builds the Linux AppImage: renderer bundle, self-contained .NET server (linux-x64), the app, then electron-builder.
// Heavy external parts (ffmpeg, AI models, CUDA libraries, OpenBDAuth, tsMuxeR) are NOT inside: the app finds them on the machine
// (see the first-run check). Output: out/dist/Muninn-<version>-x86_64.AppImage
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readdirSync, rmSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'out', 'dist');
const stage = path.join(dist, 'stage');

function run(cmd, args, cwd = root) {
  console.log(`\n$ ${cmd} ${args.join(' ')}`);
  const r = spawnSync(cmd, args, { cwd, stdio: 'inherit', env: process.env });
  if (r.status !== 0) {
    throw new Error(`${cmd} failed (${r.status})`);
  }
}

rmSync(stage, { recursive: true, force: true });
mkdirSync(stage, { recursive: true });

run('npm', ['run', 'build', '-w', 'renderer']);

// .NET server, self-contained so the machine needs no dotnet. The package also drops Windows and TensorRT libraries next to the Linux ones: remove them.
const server = path.join(stage, 'server');
run('dotnet', ['publish', 'src/Muninn.Server', '-c', 'Release', '-r', 'linux-x64', '--self-contained', '-p:DebugType=None', '-p:DebugSymbols=false', '-o', server]);
for (const f of readdirSync(server)) {
  if (/^onnxruntime.*\.dll$/i.test(f) || /tensorrt/i.test(f) || f.endsWith('.pdb')) {
    rmSync(path.join(server, f), { force: true });
  }
}

// Parts the server looks for next to itself (MUNINN_ROOT = the resources folder of the app).
mkdirSync(path.join(stage, 'renderer'), { recursive: true });
run('cp', ['-r', path.join(root, 'renderer', 'dist'), path.join(stage, 'renderer', 'dist')]);
run('cp', ['-r', path.join(root, 'bluray'), path.join(stage, 'bluray')]);
rmSync(path.join(stage, 'bluray', '__pycache__'), { recursive: true, force: true });
mkdirSync(path.join(stage, 'tools'), { recursive: true });
run('cp', ['-r', path.join(root, 'tools', 'stitch'), path.join(stage, 'tools', 'stitch')]);
const fonts = path.join(stage, 'fonts');
mkdirSync(fonts, { recursive: true });
for (const f of ['NotoSans-Regular.ttf', 'NotoSans-Bold.ttf']) {
  const src = ['/usr/share/fonts/noto', '/usr/share/fonts/truetype/noto'].map((d) => path.join(d, f)).find(existsSync);
  if (src) {
    copyFileSync(src, path.join(fonts, f));
  } else {
    console.warn(`warning: ${f} not found on this machine; the disc menus will use the font of the target system`);
  }
}

run('npm', ['run', 'build', '-w', 'app']);
run(path.join(root, 'node_modules', '.bin', 'electron-builder'), ['--linux', 'AppImage', '--x64', '--publish', 'never', '--config', 'electron-builder.config.cjs'], path.join(root, 'app'));

const out = readdirSync(dist).find((f) => f.endsWith('.AppImage'));
if (!out) {
  throw new Error('No AppImage was produced.');
}
const file = path.join(dist, out);
console.log(`\nAppImage: ${file} (${(statSync(file).size / 1e6).toFixed(0)} MB)`);
