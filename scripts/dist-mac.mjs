// macOS part of scripts/dist.mjs: fills app/bin/mac-<arch>/ with the programs listed (URL + SHA-256) in scripts/mac-bundle.json.
// Nothing here is committed: app/bin/*/* is git-ignored. electron-builder copies the folder into the app (extraResources) and the server finds it through MUNINN_BIN.
//   app/bin/mac-<arch>/{ffmpeg,ffprobe,tsMuxeR,whisper-cli,piper}   piper-dist/   openbdauth/   python/
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { chmodSync, cpSync, existsSync, mkdirSync, readFileSync, readdirSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { applyDemuxPatch } from './win-deps.mjs';

function sh(cmd, args, cwd) {
  console.log(`$ ${cmd} ${args.join(' ')}`);
  const r = spawnSync(cmd, args, { cwd, stdio: 'inherit' });
  if (r.status !== 0) {
    throw new Error(`${cmd} failed (${r.status})`);
  }
}

async function download(entry, cacheDir) {
  mkdirSync(cacheDir, { recursive: true });
  const file = path.join(cacheDir, entry.sha256.slice(0, 16) + '-' + path.basename(new URL(entry.url).pathname));
  if (!existsSync(file) || sha256(file) !== entry.sha256) {
    console.log(`download ${entry.url}`);
    const res = await fetch(entry.url, { redirect: 'follow' });
    if (!res.ok) {
      throw new Error(`${entry.url}: HTTP ${res.status}`);
    }
    writeFileSync(file, Buffer.from(await res.arrayBuffer()));
  }
  const actual = sha256(file);
  if (actual !== entry.sha256) {
    rmSync(file, { force: true });
    throw new Error(`${entry.url}: SHA-256 is ${actual}, the manifest says ${entry.sha256}`);
  }
  return file;
}

function sha256(file) {
  return createHash('sha256').update(readFileSync(file)).digest('hex');
}

function extract(archive, dest) {
  rmSync(dest, { recursive: true, force: true });
  mkdirSync(dest, { recursive: true });
  if (archive.endsWith('.zip')) {
    sh('unzip', ['-q', '-o', archive, '-d', dest]);
  } else {
    sh('tar', ['-xzf', archive, '-C', dest]);
  }
  return dest;
}

function findFile(dir, name) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) {
      const hit = findFile(p, name);
      if (hit) {
        return hit;
      }
    } else if (e.name === name) {
      return p;
    }
  }
  return null;
}

/** @param {string} root repository root @param {'x64'|'arm64'} arch */
export async function bundleMac(root, arch) {
  const m = JSON.parse(readFileSync(path.join(root, 'scripts', 'mac-bundle.json'), 'utf8'));
  const out = path.join(root, 'app', 'bin', `mac-${arch}`);
  const cache = path.join(root, 'out', 'dist', 'cache');
  const work = path.join(root, 'out', 'dist', `work-mac-${arch}`);
  rmSync(out, { recursive: true, force: true });
  mkdirSync(out, { recursive: true });
  mkdirSync(work, { recursive: true });
  const put = (src, name) => {
    const dest = path.join(out, name);
    cpSync(src, dest);
    chmodSync(dest, 0o755);
  };

  // ffmpeg / ffprobe
  for (const tool of ['ffmpeg', 'ffprobe']) {
    const dir = extract(await download(m.ffmpeg[arch][tool], cache), path.join(work, tool));
    put(findFile(dir, tool), tool);
  }

  // tsMuxeR
  put(findFile(extract(await download(m.tsmuxer[arch], cache), path.join(work, 'tsmuxer')), 'tsMuxeR'), 'tsMuxeR');

  // piper (a folder: the program and its libraries sit together)
  const piperDir = extract(await download(m.piper[arch], cache), path.join(work, 'piper'));
  cpSync(path.join(piperDir, 'piper'), path.join(out, 'piper-dist'), { recursive: true });
  chmodSync(path.join(out, 'piper-dist', 'piper'), 0o755);
  // ToolLocator looks for the file <bin>/piper: a small launcher runs the real binary from its own folder (libraries and espeak-ng-data sit there).
  const launcher = path.join(out, 'piper');
  writeFileSync(launcher, '#!/bin/sh\nexec "$(dirname "$0")/piper-dist/piper" "$@"\n');
  chmodSync(launcher, 0o755);

  // whisper-cli: built from the pinned source (static; Metal on Apple Silicon)
  const wsrc = extract(await download(m.whisper, cache), path.join(work, 'whisper'));
  const wdir = path.join(wsrc, readdirSync(wsrc)[0]);
  const osxArch = arch === 'arm64' ? 'arm64' : 'x86_64';
  sh('cmake', ['-S', wdir, '-B', path.join(wdir, 'build'), '-DCMAKE_BUILD_TYPE=Release', '-DBUILD_SHARED_LIBS=OFF', `-DCMAKE_OSX_ARCHITECTURES=${osxArch}`, '-DGGML_NATIVE=OFF', '-DWHISPER_BUILD_TESTS=OFF', '-DWHISPER_BUILD_EXAMPLES=ON']);
  sh('cmake', ['--build', path.join(wdir, 'build'), '--config', 'Release', '-j', '4', '--target', 'whisper-cli']);
  put(findFile(path.join(wdir, 'build'), 'whisper-cli'), 'whisper-cli');

  // OpenBDAuth: a separate program, shipped whole (LICENSE, THIRD_PARTY_LICENSES.md, licenses/ included); Muninn runs it as an external Python process.
  // The one-word tsMuxeR patch is applied here, as on Windows: the app never writes inside its signed bundle.
  const obdaDir = extract(await download(m.openbdauth, cache), path.join(work, 'obda'));
  cpSync(path.join(obdaDir, readdirSync(obdaDir)[0]), path.join(out, 'openbdauth'), { recursive: true });
  console.log(applyDemuxPatch(path.join(out, 'openbdauth')) ? 'patched OpenBDAuth (--demux removed)' : 'OpenBDAuth already patched');
  for (const f of ['LICENSE', 'THIRD_PARTY_LICENSES.md']) {
    if (!existsSync(path.join(out, 'openbdauth', f))) {
      throw new Error(`OpenBDAuth ${f} is missing from the archive; it must ship with the program.`);
    }
  }

  // Relocatable CPython + Pillow (from wheels, with the host pip: nothing of the target architecture is run)
  const pyDir = extract(await download(m.python[arch], cache), path.join(work, 'python'));
  cpSync(path.join(pyDir, 'python'), path.join(out, 'python'), { recursive: true });
  const site = readdirSync(path.join(out, 'python', 'lib')).find((d) => /^python3\.\d+$/.test(d));
  const pip = ['-m', 'pip', 'install', '--no-deps', '--only-binary=:all:', '--implementation', 'cp', '--python-version', site.replace('python', ''), '--target', path.join(out, 'python', 'lib', site, 'site-packages'), `Pillow==${m.python.pillow}`];
  for (const p of m.python.pillowPlatforms[arch]) {
    pip.push('--platform', p);
  }
  sh('python3', pip);

  // Apple Silicon refuses unsigned machine code: an ad-hoc signature (no identity, no cost) is enough for the programs we downloaded or built.
  const piperLibs = readdirSync(path.join(out, 'piper-dist')).filter((f) => f.endsWith('.dylib')).map((f) => path.join('piper-dist', f));
  for (const f of ['ffmpeg', 'ffprobe', 'tsMuxeR', 'whisper-cli', path.join('piper-dist', 'piper'), ...piperLibs]) {
    sh('codesign', ['--force', '--sign', '-', path.join(out, f)]);
  }

  rmSync(work, { recursive: true, force: true });
  console.log(`macOS bundle for ${arch}: ${out}`);
}
