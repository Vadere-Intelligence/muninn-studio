// Checks the app scripts/dist.mjs has just packed (the unpacked folder electron-builder turns into the installer) before it is uploaded:
// licence files, fonts, the icon, bundled tools, CPU architecture, no symbolic link that leaves the bundle, and on macOS the signature and minimum system.
// Exits with a non-zero code and lists every problem found. Run after `node scripts/dist.mjs` on the same machine: node scripts/verify-dist.mjs
import { spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { existsSync, lstatSync, mkdtempSync, openSync, readFileSync, readSync, closeSync, readdirSync, readlinkSync, realpathSync, rmSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dist = path.join(root, 'out', 'dist');
const problems = [];
const fail = (msg) => problems.push(msg);
const ok = (msg) => console.log(`ok   ${msg}`);

function out(cmd, args) {
  const r = spawnSync(cmd, args, { encoding: 'utf8' });
  if (r.status !== 0) {
    fail(`${cmd} ${args.join(' ')} failed: ${(r.stderr || r.stdout || '').trim()}`);
    return null;
  }
  return r.stdout.trim();
}

function mustExist(base, rel) {
  if (existsSync(path.join(base, rel))) {
    ok(rel);
  } else {
    fail(`missing: ${rel}`);
  }
}

function mustNotExist(base, rel) {
  if (existsSync(path.join(base, rel))) {
    fail(`should not be shipped: ${rel}`);
  }
}

function* walk(dir) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    yield p;
    if (e.isDirectory() && !e.isSymbolicLink()) {
      yield* walk(p);
    }
  }
}

/** Every symbolic link must point inside the bundle (Electron.framework uses relative ones); a link to the build machine is a broken install. */
function checkLinks(bundle) {
  const top = realpathSync(bundle);
  let links = 0;
  for (const p of walk(bundle)) {
    if (!lstatSync(p).isSymbolicLink()) {
      continue;
    }
    links += 1;
    const target = readlinkSync(p);
    const resolved = path.resolve(path.dirname(p), target);
    if (path.isAbsolute(target) || !(resolved === top || resolved.startsWith(top + path.sep)) || !existsSync(resolved)) {
      fail(`symbolic link leaves the bundle or is dangling: ${path.relative(bundle, p)} -> ${target}`);
    }
  }
  ok(`${links} symbolic links, all inside the bundle`);
}

/** Machine type of a Windows PE file: 0x8664 is x64. */
function peMachine(file) {
  const fd = openSync(file, 'r');
  try {
    const head = Buffer.alloc(4096);
    readSync(fd, head, 0, head.length, 0);
    const pe = head.readUInt32LE(0x3c);
    if (head.toString('latin1', pe, pe + 4) !== 'PE\0\0') {
      return null;
    }
    return head.readUInt16LE(pe + 4);
  } finally {
    closeSync(fd);
  }
}

const icons = path.join(root, 'app', 'build', 'icons');

/** `file` (or the bytes of one) is exactly the icon `rel` of app/build/icons, which app/test/icons.test.ts checks against docs/brand. */
function sameIcon(what, data, rel) {
  if (data && readFileSync(path.join(icons, rel)).equals(data)) {
    ok(`icon: ${what} is ${rel}`);
  } else {
    fail(`icon: ${what} is not app/build/icons/${rel}`);
  }
}

const read = (file) => (existsSync(file) ? readFileSync(file) : null);

/** The icons inside the AppImage itself: .DirIcon, the one of the .desktop file and the hicolor sizes (1.1.0 shipped the «M» from before the brand). */
function appImageIcons() {
  const name = readdirSync(dist).find((f) => f.endsWith('.AppImage'));
  if (!name) {
    fail('no AppImage under out/dist');
    return;
  }
  const tmp = mkdtempSync(path.join(dist, 'appimage-icons-'));
  try {
    for (const pattern of ['.DirIcon', '*.desktop', 'muninn.png', 'usr/share/icons/*']) {
      const r = spawnSync(path.join(dist, name), ['--appimage-extract', pattern], { cwd: tmp, encoding: 'utf8' });
      if (r.status !== 0) {
        fail(`--appimage-extract ${pattern} failed: ${(r.error?.message ?? r.stderr ?? '').trim()}`);
      }
    }
    const app = path.join(tmp, 'squashfs-root');
    sameIcon('.DirIcon', read(path.join(app, '.DirIcon')), 'linux/512x512.png');
    sameIcon('muninn.png', read(path.join(app, 'muninn.png')), 'linux/512x512.png');
    for (const f of readdirSync(path.join(icons, 'linux'))) {
      const size = path.basename(f, '.png');
      sameIcon(`hicolor/${size}`, read(path.join(app, 'usr', 'share', 'icons', 'hicolor', size, 'apps', 'muninn.png')), `linux/${f}`);
    }
    const entry = read(path.join(app, 'muninn.desktop'))?.toString() ?? '';
    for (const line of ['Icon=muninn', 'StartupWMClass=muninn']) {
      if (entry.split('\n').includes(line)) {
        ok(`muninn.desktop: ${line}`);
      } else {
        fail(`muninn.desktop has no ${line}`);
      }
    }
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
}

/** The icon of the DMG's volume, and of the app inside it. */
function dmgIcons() {
  const name = readdirSync(dist).find((f) => f.endsWith('.dmg'));
  if (!name) {
    fail('no DMG under out/dist');
    return;
  }
  const mount = mkdtempSync(path.join(dist, 'dmg-icons-'));
  if (out('hdiutil', ['attach', '-nobrowse', '-readonly', '-mountpoint', mount, path.join(dist, name)]) === null) {
    rmSync(mount, { recursive: true, force: true });
    return;
  }
  try {
    sameIcon('the DMG volume', read(path.join(mount, '.VolumeIcon.icns')), 'icon.icns');
    sameIcon('Muninn.app in the DMG', read(path.join(mount, 'Muninn.app', 'Contents', 'Resources', 'icon.icns')), 'icon.icns');
  } finally {
    // never delete the folder while the volume may still be on it
    if (out('hdiutil', ['detach', '-force', mount]) !== null) {
      rmSync(mount, { recursive: true, force: true });
    }
  }
}

/** Every picture of icon.ico is inside the .exe, byte by byte (that is how Windows resources keep them). */
function exeIcon(file) {
  const exe = read(file);
  const ico = readFileSync(path.join(icons, 'icon.ico'));
  for (let i = 0; i < ico.readUInt16LE(4); i += 1) {
    const at = 6 + 16 * i;
    const size = ico.readUInt8(at) || 256;
    const start = ico.readUInt32LE(at + 12);
    if (!exe || !exe.includes(ico.subarray(start, start + ico.readUInt32LE(at + 8)))) {
      fail(`icon: ${path.basename(file)} does not carry the ${size} px picture of icon.ico`);
      return;
    }
  }
  ok(`icon: ${path.basename(file)} carries every size of icon.ico`);
}

function common(resources) {
  for (const f of ['LICENSE', 'THIRD_PARTY_NOTICES.md']) {
    mustExist(resources, f);
  }
  for (const f of ['NotoSans-Regular.ttf', 'NotoSans-Bold.ttf', 'NotoSerif-Regular.ttf', 'NotoSerif-Bold.ttf', 'OFL.txt']) {
    mustExist(resources, path.join('fonts', f));
  }
  for (const f of ['LICENSES.md', 'OFL-1.1-text.txt', 'Apache-2.0-text.txt', 'fonts.css']) {
    mustExist(resources, path.join('renderer', 'dist', 'fonts', f));
  }
  mustExist(resources, 'app.asar');
  mustExist(resources, 'agent-rules.cjs');
  if (existsSync(path.join(resources, 'app.asar'))) {
    const asar = createRequire(import.meta.url)('@electron/asar');
    const files = asar.listPackage(path.join(resources, 'app.asar'));
    const modules = files.filter((f) => /[\\/]node_modules[\\/]/.test(f));
    if (modules.length > 0) {
      fail(`app.asar carries ${modules.length} files under node_modules (the app is bundled: none is needed)`);
    } else {
      ok(`app.asar: ${files.length} entries, no node_modules`);
    }
    // the window's icon, and the ones the Linux launcher installs
    for (const f of readdirSync(path.join(icons, 'linux'))) {
      const packed = path.join('dist', 'icons', f);
      sameIcon(`app.asar ${packed}`, files.includes(path.sep + packed) ? asar.extractFile(path.join(resources, 'app.asar'), packed) : null, `linux/${f}`);
    }
  }
  mustExist(resources, 'bluray');
  mustNotExist(resources, 'default_app.asar');
}

function linux() {
  const app = path.join(dist, 'linux-unpacked');
  const resources = path.join(app, 'resources');
  common(resources);
  mustExist(app, 'muninn');
  mustExist(resources, path.join('server', 'muninn-server'));
  for (const f of ['muninn', path.join('resources', 'server', 'muninn-server')]) {
    const desc = out('file', ['-b', path.join(app, f)]);
    if (desc !== null && !/x86-64/.test(desc)) {
      fail(`${f} is not x86-64: ${desc}`);
    } else if (desc !== null) {
      ok(`${f}: x86-64`);
    }
  }
  appImageIcons();
  checkLinks(app);
}

function windows() {
  const app = path.join(dist, 'win-unpacked');
  const resources = path.join(app, 'resources');
  const bin = path.join(resources, 'bin', 'win-x64');
  common(resources);
  mustExist(app, 'Muninn.exe');
  exeIcon(path.join(app, 'Muninn.exe'));
  for (const f of readdirSync(dist).filter((x) => x.endsWith('.exe'))) {
    exeIcon(path.join(dist, f));
  }
  mustExist(resources, path.join('server', 'muninn-server.exe'));
  for (const f of ['ffmpeg.exe', 'ffprobe.exe', 'tsMuxeR.exe', 'whisper-cli.exe', 'whisper.dll', 'ggml.dll', 'piper.exe', 'espeak-ng-data', path.join('python', 'python.exe'), path.join('openbdauth', 'main.py')]) {
    mustExist(bin, f);
  }
  for (const f of ['LICENSE', 'THIRD_PARTY_LICENSES.md', 'licenses', 'MUNINN-CHANGES.txt']) {
    mustExist(bin, path.join('openbdauth', f));
  }
  for (const f of ['ffmpeg-LICENSE.txt', 'ffmpeg-BUILD-README.txt', 'ffmpeg-SOURCE.txt', path.join('tsMuxeR', 'LICENSE'), path.join('tsMuxeR', 'NOTICE'), 'whisper.cpp-LICENSE.txt', 'piper-LICENSE.txt', 'espeak-ng-COPYING.txt', 'onnxruntime-LICENSE.txt']) {
    mustExist(bin, path.join('licenses', f));
  }
  for (const f of ['llama.dll', 'parakeet.dll', 'SDL2.dll', 'ffplay.exe', 'tsMuxerGUI.exe']) {
    mustNotExist(bin, f);
  }
  for (const f of [path.join(app, 'Muninn.exe'), path.join(resources, 'server', 'muninn-server.exe'), ...['ffmpeg.exe', 'ffprobe.exe', 'tsMuxeR.exe', 'whisper-cli.exe', 'piper.exe', path.join('python', 'python.exe')].map((x) => path.join(bin, x))]) {
    if (existsSync(f)) {
      const m = peMachine(f);
      if (m === 0x8664) {
        ok(`${path.basename(f)}: x64`);
      } else {
        fail(`${path.relative(app, f)} is not x64 (machine 0x${m?.toString(16)})`);
      }
    }
  }
  const pil = out(path.join(bin, 'python', 'python.exe'), ['-c', 'import PIL.Image, sys; print(PIL.__version__)']);
  if (pil) {
    ok(`bundled Python imports Pillow ${pil}`);
  }
  checkLinks(app);
}

function mac() {
  const folder = readdirSync(dist).find((d) => /^mac/.test(d) && statSync(path.join(dist, d)).isDirectory() && readdirSync(path.join(dist, d)).some((f) => f.endsWith('.app')));
  if (!folder) {
    fail('no unpacked .app under out/dist');
    return;
  }
  const appName = readdirSync(path.join(dist, folder)).find((f) => f.endsWith('.app'));
  const app = path.join(dist, folder, appName);
  if (appName !== 'Muninn.app') {
    fail(`the bundle is called ${appName}, expected Muninn.app`);
  }
  const resources = path.join(app, 'Contents', 'Resources');
  const bin = path.join(resources, 'bin', 'mac-arm64');
  common(resources);
  mustExist(resources, path.join('server', 'muninn-server'));
  mustExist(resources, path.join('server', 'libonnxruntime.dylib'));
  const plistIcon = out('plutil', ['-extract', 'CFBundleIconFile', 'raw', path.join(app, 'Contents', 'Info.plist')]);
  sameIcon('Muninn.app', plistIcon && read(path.join(resources, plistIcon)), 'icon.icns');
  dmgIcons();
  for (const f of ['ffmpeg', 'ffprobe', 'tsMuxeR', 'whisper-cli', path.join('python', 'bin', 'python3'), path.join('openbdauth', 'main.py')]) {
    mustExist(bin, f);
  }
  for (const f of ['LICENSE', 'THIRD_PARTY_LICENSES.md', 'licenses', 'MUNINN-CHANGES.txt']) {
    mustExist(bin, path.join('openbdauth', f));
  }
  for (const f of ['ffmpeg-COPYING.GPLv3.txt', 'ffmpeg-versions.txt', 'ffmpeg-SOURCE.txt', path.join('tsMuxeR', 'LICENSE'), path.join('tsMuxeR', 'NOTICE'), 'whisper.cpp-LICENSE.txt']) {
    mustExist(bin, path.join('licenses', f));
  }
  for (const f of ['piper', 'piper-dist']) {
    mustNotExist(bin, f);
  }
  mustNotExist(path.join(app, '..'), 'mac-x64');

  // Every Mach-O file in the bundle must be arm64 (universal files must contain arm64).
  let machO = 0;
  for (const p of walk(app)) {
    const st = lstatSync(p);
    if (!st.isFile() || st.size < 4096) {
      continue;
    }
    const fd = openSync(p, 'r');
    const magic = Buffer.alloc(4);
    readSync(fd, magic, 0, 4, 0);
    closeSync(fd);
    const m = magic.readUInt32BE(0);
    if (![0xcffaedfe, 0xcafebabe, 0xfeedfacf].includes(m)) {
      continue;
    }
    if (m === 0xcafebabe && p.endsWith('.class')) {
      continue;
    }
    const archs = out('lipo', ['-archs', p]);
    if (archs === null) {
      continue;
    }
    machO += 1;
    if (!archs.split(/\s+/).includes('arm64')) {
      fail(`${path.relative(app, p)} is ${archs}, not arm64`);
    }
  }
  ok(`${machO} Mach-O files, all with arm64`);

  // The minimum macOS: Info.plist and whisper-cli (cmake used to take the runner's own version).
  const minimum = out('plutil', ['-extract', 'LSMinimumSystemVersion', 'raw', path.join(app, 'Contents', 'Info.plist')]);
  if (minimum !== null && minimum !== '14.0') {
    fail(`LSMinimumSystemVersion is ${minimum}, expected 14.0`);
  } else if (minimum !== null) {
    ok('LSMinimumSystemVersion 14.0');
  }
  const build = out('vtool', ['-show-build', path.join(bin, 'whisper-cli')]);
  const minos = build?.match(/minos\s+([\d.]+)/)?.[1];
  if (minos && Number.parseFloat(minos) > 14) {
    fail(`whisper-cli needs macOS ${minos}`);
  } else if (minos) {
    ok(`whisper-cli minos ${minos}`);
  }

  // Ad-hoc signature over the whole bundle, internally consistent.
  if (out('codesign', ['--verify', '--deep', '--strict', '--verbose=2', app]) !== null) {
    ok('codesign --verify --deep --strict');
  }
  const pil = out(path.join(bin, 'python', 'bin', 'python3'), ['-c', 'import PIL.Image; print(PIL.__version__)']);
  if (pil) {
    ok(`bundled Python imports Pillow ${pil}`);
  }
  checkLinks(app);
}

({ linux, win32: windows, darwin: mac })[process.platform]();
if (problems.length > 0) {
  console.error(`\n${problems.length} problem(s):`);
  for (const p of problems) {
    console.error(`FAIL ${p}`);
  }
  process.exit(1);
}
console.log('\nThe packed app looks complete.');
