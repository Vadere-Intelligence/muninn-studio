// Builds the installer of the OS it runs on (Linux AppImage, Windows NSIS, macOS dmg): renderer bundle, self-contained .NET server, the app, then electron-builder.
// Linux: heavy external parts (ffmpeg, AI models, CUDA libraries, OpenBDAuth, tsMuxeR) are NOT inside: the app finds them on the machine
// (see the first-run check). Windows: ffmpeg, tsMuxeR, Piper, whisper-cli and OpenBDAuth (+ its own Python) are downloaded pinned and bundled (scripts/win-deps.json). Output: out/dist/Muninn-<version>-x86_64.AppImage
import { spawnSync } from 'node:child_process';
import { copyFileSync, cpSync, existsSync, mkdirSync, readdirSync, rmSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { fetchWindowsDeps } from './win-deps.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'out', 'dist');
const stage = path.join(dist, 'stage');

// Target of this build. MUNINN_DIST_ARCH=arm64 builds the other macOS flavour (default: the machine's own).
const arch = process.env.MUNINN_DIST_ARCH ?? (process.arch === 'arm64' ? 'arm64' : 'x64');
const target = {
  linux: { rid: `linux-${arch}`, flags: ['--linux', 'AppImage'], ext: '.AppImage' },
  win32: { rid: `win-${arch}`, flags: ['--win', 'nsis'], ext: '.exe' },
  darwin: { rid: `osx-${arch}`, flags: ['--mac', 'dmg'], ext: '.dmg' },
}[process.platform];
if (!target) {
  throw new Error(`Unsupported platform ${process.platform}`);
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
for (const f of process.platform === 'linux' ? readdirSync(server) : []) {
  if (/^onnxruntime.*\.dll$/i.test(f) || /tensorrt/i.test(f) || f.endsWith('.pdb')) {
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
const fonts = path.join(stage, 'fonts');
mkdirSync(fonts, { recursive: true });
if (process.platform === 'win32') {
  // Windows: pinned downloads (ffmpeg, tsMuxeR, Piper, whisper-cli, OpenBDAuth + its Python, Noto fonts) listed with their SHA-256 in scripts/win-deps.json.
  await fetchWindowsDeps(root, stage);
}
for (const f of process.platform === 'win32' ? [] : ['NotoSans-Regular.ttf', 'NotoSans-Bold.ttf']) {
  // Font folders per OS: the Windows/macOS ports add theirs (or bundle the fonts in the repository).
  const src = ['/usr/share/fonts/noto', '/usr/share/fonts/truetype/noto', ...(process.env.MUNINN_FONT_SOURCES ?? '').split(path.delimiter).filter(Boolean)].map((d) => path.join(d, f)).find(existsSync);
  if (src) {
    copyFileSync(src, path.join(fonts, f));
  } else {
    console.warn(`warning: ${f} not found on this machine; the disc menus will use the font of the target system`);
  }
}

if (process.platform === 'darwin') {
  // ffmpeg, tsMuxeR, piper, whisper-cli, OpenBDAuth + Python go to app/bin/mac-<arch>/ (see scripts/mac-bundle.json); skip with MUNINN_DIST_NO_BUNDLE=1.
  if (process.env.MUNINN_DIST_NO_BUNDLE !== '1') {
    const { bundleMac } = await import('./dist-mac.mjs');
    await bundleMac(root, arch);
  }
}

run('npm', ['run', 'build', '-w', 'app']);
run(path.join(root, 'node_modules', '.bin', process.platform === 'win32' ? 'electron-builder.cmd' : 'electron-builder'), [...target.flags, `--${arch}`, '--publish', 'never', '--config', 'electron-builder.config.cjs'], path.join(root, 'app'));

const out = readdirSync(dist).find((f) => f.endsWith(target.ext));
if (!out) {
  throw new Error('No installer was produced.');
}
const file = path.join(dist, out);
console.log(`\nInstaller: ${file} (${(statSync(file).size / 1e6).toFixed(0)} MB)`);
