// macOS part of scripts/dist.mjs: fills app/bin/mac-arm64/ with the programs listed (URL + SHA-256) in scripts/mac-bundle.json.
// Nothing here is committed: app/bin/*/* is git-ignored. electron-builder copies the folder into the app (extraResources) and the server finds it through MUNINN_BIN.
//   app/bin/mac-arm64/{ffmpeg,ffprobe,tsMuxeR,whisper-cli}   openbdauth/   python/   licenses/
// Apple Silicon only: ONNX Runtime 1.30 ships no macOS x86_64 library, so an Intel build could not run the AI features.
// Piper is not bundled on macOS: the upstream macOS tarballs lack the libraries piper needs (and the arm64 one is x86_64).
import { spawnSync } from 'node:child_process';
import { chmodSync, cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { applyDemuxPatch, download, fetchLicenses, requireFiles } from './dist-common.mjs';

function sh(cmd, args, cwd) {
  console.log(`$ ${cmd} ${args.join(' ')}`);
  const r = spawnSync(cmd, args, { cwd, stdio: 'inherit' });
  if (r.status !== 0) {
    throw new Error(`${cmd} failed (${r.status})`);
  }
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
  if (arch !== 'arm64') {
    throw new Error('The macOS build is Apple Silicon only (arm64): ONNX Runtime 1.30 has no macOS x86_64 library.');
  }
  const m = JSON.parse(readFileSync(path.join(root, 'scripts', 'mac-bundle.json'), 'utf8'));
  const out = path.join(root, 'app', 'bin', `mac-${arch}`);
  const cache = path.join(root, 'out', 'dist', 'cache');
  const work = path.join(root, 'out', 'dist', `work-mac-${arch}`);
  const licenses = path.join(out, 'licenses');
  rmSync(out, { recursive: true, force: true });
  mkdirSync(licenses, { recursive: true });
  mkdirSync(work, { recursive: true });
  const put = (src, name) => {
    const dest = path.join(out, name);
    cpSync(src, dest, { dereference: true });
    chmodSync(dest, 0o755);
  };

  // ffmpeg / ffprobe (GPL-3.0 build): the licence text, the exact configuration and library versions, and where the source is
  for (const tool of ['ffmpeg', 'ffprobe']) {
    const dir = extract(await download(m.ffmpeg[tool], cache), path.join(work, tool));
    put(findFile(dir, tool), tool);
  }
  cpSync(await download(m.ffmpeg.versions, cache), path.join(licenses, 'ffmpeg-versions.txt'));
  await fetchLicenses(root, ['ffmpeg-COPYING.GPLv3.txt'], licenses, cache);
  writeFileSync(
    path.join(licenses, 'ffmpeg-SOURCE.txt'),
    `ffmpeg: ${m.ffmpeg.ffmpeg.url}\nffprobe: ${m.ffmpeg.ffprobe.url}\nFFmpeg source of this build: ${m.ffmpeg.sourceUrl}\nBuild scripts: ${m.ffmpeg.buildScripts}\nConfiguration and library versions: ffmpeg-versions.txt\nLicence: GPL-3.0 (ffmpeg-COPYING.GPLv3.txt). See THIRD_PARTY_NOTICES.md in the Resources folder.\n`,
  );

  // tsMuxeR: the command-line program only (not the GUI app of the zip), with its licence files
  const ts = extract(await download(m.tsmuxer, cache), path.join(work, 'tsmuxer'));
  requireFiles(ts, ['tsMuxeR', 'LICENSE', 'NOTICE'], 'tsMuxeR');
  put(path.join(ts, 'tsMuxeR'), 'tsMuxeR');
  mkdirSync(path.join(licenses, 'tsMuxeR'), { recursive: true });
  for (const f of readdirSync(ts)) {
    if (f !== 'tsMuxeR' && !f.endsWith('.app')) {
      cpSync(path.join(ts, f), path.join(licenses, 'tsMuxeR', f), { recursive: true, dereference: true });
    }
  }

  // whisper-cli: built from the pinned source (static; Metal), for the app's minimum macOS (cmake would otherwise take the runner's own version)
  const wsrc = extract(await download(m.whisper, cache), path.join(work, 'whisper'));
  const wdir = path.join(wsrc, readdirSync(wsrc)[0]);
  sh('cmake', ['-S', wdir, '-B', path.join(wdir, 'build'), '-DCMAKE_BUILD_TYPE=Release', '-DBUILD_SHARED_LIBS=OFF', '-DCMAKE_OSX_ARCHITECTURES=arm64', `-DCMAKE_OSX_DEPLOYMENT_TARGET=${m.deploymentTarget}`, '-DGGML_NATIVE=OFF', '-DWHISPER_BUILD_TESTS=OFF', '-DWHISPER_BUILD_EXAMPLES=ON']);
  sh('cmake', ['--build', path.join(wdir, 'build'), '--config', 'Release', '-j', '4', '--target', 'whisper-cli']);
  put(findFile(path.join(wdir, 'build'), 'whisper-cli'), 'whisper-cli');
  cpSync(path.join(wdir, 'LICENSE'), path.join(licenses, 'whisper.cpp-LICENSE.txt'));

  // OpenBDAuth: a separate program, shipped whole with its licence files (upstream has no NOTICE). The one-line patch is applied here, at build time,
  // so nothing is ever written inside the app bundle at run time; MUNINN-CHANGES.txt says what changed.
  const obdaDir = extract(await download(m.openbdauth, cache), path.join(work, 'obda'));
  cpSync(path.join(obdaDir, readdirSync(obdaDir)[0]), path.join(out, 'openbdauth'), { recursive: true, dereference: true });
  requireFiles(path.join(out, 'openbdauth'), ['LICENSE', 'THIRD_PARTY_LICENSES.md', 'licenses'], 'OpenBDAuth');
  console.log(applyDemuxPatch(path.join(out, 'openbdauth')) ? 'patched OpenBDAuth (--demux removed, MUNINN-CHANGES.txt written)' : 'OpenBDAuth already patched');
  requireFiles(path.join(out, 'openbdauth'), ['MUNINN-CHANGES.txt'], 'OpenBDAuth');

  // Relocatable CPython + Pillow (from its wheel, with the host pip: nothing of the target architecture is run). The archive links python3 -> python3.12
  // and friends: dereference so no link can end up pointing at this machine.
  const pyDir = extract(await download(m.python, cache), path.join(work, 'python'));
  const py = path.join(out, 'python');
  cpSync(path.join(pyDir, 'python'), py, { recursive: true, dereference: true });
  const site = readdirSync(path.join(py, 'lib')).find((d) => /^python3\.\d+$/.test(d));
  // Not needed by OpenBDAuth: the test suite, IDLE, Tk and the bundled pip wheels.
  for (const d of ['test', 'idlelib', 'tkinter', 'turtledemo', 'ensurepip']) {
    rmSync(path.join(py, 'lib', site, d), { recursive: true, force: true });
  }
  for (const f of readdirSync(path.join(py, 'lib'))) {
    if (/^(tcl|tk|itcl|thread)\d/i.test(f) || /^lib(tcl|tk)\d.*\.dylib$/.test(f)) {
      rmSync(path.join(py, 'lib', f), { recursive: true, force: true });
    }
  }
  const requirements = path.join(work, 'pillow-requirements.txt');
  writeFileSync(requirements, `Pillow==${m.python.pillow} ${m.python.pillowSha256.map((h) => `--hash=sha256:${h}`).join(' ')}\n`);
  sh('python3', ['-m', 'pip', 'install', '--no-cache-dir', '--no-deps', '--require-hashes', '--only-binary=:all:', '--implementation', 'cp', '--python-version', site.replace('python', ''), '--platform', m.python.pillowPlatform, '--target', path.join(py, 'lib', site, 'site-packages'), '-r', requirements]);
  if (!existsSync(path.join(py, 'bin', 'python3'))) {
    throw new Error('python/bin/python3 is missing: the server looks for it there.');
  }

  // Apple Silicon refuses unsigned machine code: an ad-hoc signature (no identity, no cost) for the programs we downloaded or built.
  // electron-builder signs the whole app ad hoc afterwards (mac.identity '-').
  for (const f of ['ffmpeg', 'ffprobe', 'tsMuxeR', 'whisper-cli']) {
    sh('codesign', ['--force', '--sign', '-', path.join(out, f)]);
  }

  rmSync(work, { recursive: true, force: true });
  console.log(`macOS bundle for ${arch}: ${out}`);
}
