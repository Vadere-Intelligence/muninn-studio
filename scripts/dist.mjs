// Builds the installer of the OS it runs on (Linux AppImage, Windows NSIS, macOS dmg for Apple Silicon): renderer bundle, self-contained .NET server,
// the app, then electron-builder. Every installer carries LICENSE, THIRD_PARTY_NOTICES.md and the disc-menu fonts (scripts/shared-deps.json).
// Linux: heavy external parts (ffmpeg, AI models, CUDA libraries, OpenBDAuth, tsMuxeR) are NOT inside: the app finds them on the machine (see the
// first-run check). Windows: ffmpeg, tsMuxeR, Piper, whisper-cli and OpenBDAuth (+ its own Python) are downloaded pinned and bundled (scripts/win-deps.json).
// macOS: ffmpeg, tsMuxeR, whisper-cli and OpenBDAuth (+ Python), see scripts/mac-bundle.json.
// Output: out/dist/Muninn-<version>-x86_64.AppImage, Muninn-<version>-win-x64.exe or Muninn-<version>-mac-arm64.dmg; scripts/verify-dist.mjs checks it.
import { spawnSync } from 'node:child_process';
import { copyFileSync, cpSync, mkdirSync, readdirSync, rmSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { fetchFonts } from './dist-common.mjs';
import { fetchWindowsDeps } from './win-deps.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'out', 'dist');
const stage = path.join(dist, 'stage');

// Target of this build (default: the machine's own architecture). macOS is arm64 only: ONNX Runtime 1.30 has no macOS x86_64 library.
const arch = process.env.MUNINN_DIST_ARCH ?? (process.arch === 'arm64' ? 'arm64' : 'x64');
const target = {
  linux: { rid: `linux-${arch}`, flags: ['--linux', 'AppImage'], ext: '.AppImage' },
  win32: { rid: `win-${arch}`, flags: ['--win', 'nsis'], ext: '.exe' },
  darwin: { rid: `osx-${arch}`, flags: ['--mac', 'dmg'], ext: '.dmg' },
}[process.platform];
if (!target) {
  throw new Error(`Unsupported platform ${process.platform}`);
}
if (process.platform === 'darwin' && arch !== 'arm64') {
  throw new Error('The macOS build is Apple Silicon only (arm64): ONNX Runtime 1.30 has no macOS x86_64 library.');
}

function run(cmd, args, cwd = root) {
  console.log(`\n$ ${cmd} ${args.join(' ')}`);
  // npm and the electron-builder shim are .cmd files on Windows
  const r = spawnSync(cmd, args, { cwd, stdio: 'inherit', env: process.env, shell: process.platform === 'win32' && /^(npm|.*\.cmd)$/.test(cmd) });
  if (r.status !== 0) {
    throw new Error(`${cmd} failed (${r.status})`);
  }
}

rmSync(stage, { recursive: true, force: true });
mkdirSync(stage, { recursive: true });

run('npm', ['run', 'build', '-w', 'renderer']);

// .NET server, self-contained so the machine needs no dotnet. The package also drops Windows and TensorRT libraries next to the Linux ones: remove them.
const server = path.join(stage, 'server');
run('dotnet', ['publish', 'src/Muninn.Server', '-c', 'Release', '-r', target.rid, '--self-contained', '-p:DebugType=None', '-p:DebugSymbols=false', '-o', server]);
for (const f of readdirSync(server)) {
  const linuxJunk = process.platform === 'linux' && /^onnxruntime.*\.dll$/i.test(f);
  // The TensorRT provider needs a TensorRT install nobody has; import libraries (.lib) and symbols are build leftovers.
  if (linuxJunk || /tensorrt/i.test(f) || f.endsWith('.pdb') || /\.lib$/i.test(f)) {
    rmSync(path.join(server, f), { force: true });
  }
}

// Parts the server looks for next to itself (MUNINN_ROOT = the resources folder of the app).
mkdirSync(path.join(stage, 'renderer'), { recursive: true });
cpSync(path.join(root, 'renderer', 'dist'), path.join(stage, 'renderer', 'dist'), { recursive: true });
cpSync(path.join(root, 'bluray'), path.join(stage, 'bluray'), { recursive: true });
rmSync(path.join(stage, 'bluray', '__pycache__'), { recursive: true, force: true });
mkdirSync(path.join(stage, 'tools'), { recursive: true });
cpSync(path.join(root, 'tools', 'stitch'), path.join(stage, 'tools', 'stitch'), { recursive: true });
// The disc-menu fonts: the same pinned Noto Sans files (and their OFL text) on every OS, never the fonts of the build machine.
await fetchFonts(root, stage, path.join(dist, 'downloads'));
// Muninn's licence and the third-party notices travel with every installer (electron-builder puts them in the resources folder).
copyFileSync(path.join(root, 'LICENSE'), path.join(stage, 'LICENSE'));
copyFileSync(path.join(root, 'THIRD_PARTY_NOTICES.md'), path.join(stage, 'THIRD_PARTY_NOTICES.md'));
if (process.platform === 'win32') {
  // Windows: pinned downloads (ffmpeg, tsMuxeR, Piper, whisper-cli, OpenBDAuth + its Python) listed with their SHA-256 in scripts/win-deps.json.
  await fetchWindowsDeps(root);
}

if (process.platform === 'darwin') {
  // ffmpeg, tsMuxeR, whisper-cli, OpenBDAuth + Python go to app/bin/mac-<arch>/ (see scripts/mac-bundle.json); skip with MUNINN_DIST_NO_BUNDLE=1.
  if (process.env.MUNINN_DIST_NO_BUNDLE !== '1') {
    const { bundleMac } = await import('./dist-mac.mjs');
    await bundleMac(root, arch);
  }
}

run('npm', ['run', 'build', '-w', 'app']);
// The editing rules for the agent server, next to the server's other parts (it looks for them in MUNINN_ROOT).
copyFileSync(path.join(root, 'app', 'dist-electron', 'agent-rules.cjs'), path.join(stage, 'agent-rules.cjs'));
run(path.join(root, 'node_modules', '.bin', process.platform === 'win32' ? 'electron-builder.cmd' : 'electron-builder'), [...target.flags, `--${arch}`, '--publish', 'never', '--config', 'electron-builder.config.cjs'], path.join(root, 'app'));

const out = readdirSync(dist).find((f) => f.endsWith(target.ext));
if (!out) {
  throw new Error('No installer was produced.');
}
const file = path.join(dist, out);
console.log(`\nInstaller: ${file} (${(statSync(file).size / 1e6).toFixed(0)} MB)`);
