// Downloads the pinned Windows programs listed in scripts/win-deps.json (SHA-256 checked) and lays them out in app/bin/win-x64/, with their licence
// texts in app/bin/win-x64/licenses/. Nothing downloaded is ever committed (app/bin/*/ is ignored). Cached in out/dist/downloads between runs.
import { spawnSync } from 'node:child_process';
import { copyFileSync, cpSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { applyDemuxPatch, download, fetchLicenses, requireFiles } from './dist-common.mjs';

function sh(cmd, args, cwd) {
  const r = spawnSync(cmd, args, { cwd, stdio: 'inherit' });
  if (r.status !== 0) {
    throw new Error(`${cmd} ${args.join(' ')} failed (${r.status})`);
  }
}

// bsdtar (Windows 10+, macOS) opens zip files; elsewhere unzip does.
function unzip(zip, dest) {
  rmSync(dest, { recursive: true, force: true });
  mkdirSync(dest, { recursive: true });
  if (process.platform === 'linux') {
    sh('unzip', ['-q', zip, '-d', dest]);
  } else {
    // Git Bash puts GNU tar first, which reads "D:\..." as a remote host: use the system bsdtar.
    const tar = process.platform === 'win32' ? `${process.env.SystemRoot ?? 'C:\\Windows'}\\System32\\tar.exe` : 'tar';
    sh(tar, ['-xf', zip, '-C', dest]);
  }
}

function copyMatching(dir, pattern, to) {
  mkdirSync(to, { recursive: true });
  for (const f of readdirSync(dir)) {
    if (pattern.test(f)) {
      copyFileSync(path.join(dir, f), path.join(to, f));
    }
  }
}

/**
 * @param {string} root repository root
 */
export async function fetchWindowsDeps(root) {
  const manifest = JSON.parse(readFileSync(path.join(root, 'scripts', 'win-deps.json'), 'utf8'));
  const bin = path.join(root, 'app', 'bin', 'win-x64');
  const cache = path.join(root, 'out', 'dist', 'downloads');
  const work = path.join(root, 'out', 'dist', 'unpacked');
  rmSync(bin, { recursive: true, force: true });
  mkdirSync(bin, { recursive: true });
  writeFileSync(path.join(bin, '.gitkeep'), '');
  const licenses = path.join(bin, 'licenses');
  mkdirSync(licenses, { recursive: true });

  // ffmpeg + ffprobe, with the build's licence and its README (configuration and versions of every library linked in: what the GPL source must match)
  const ff = path.join(work, 'ffmpeg');
  unzip(await download(manifest.ffmpeg, cache), ff);
  const ffRoot = path.join(ff, manifest.ffmpeg.folder);
  copyMatching(path.join(ffRoot, 'bin'), /^(ffmpeg|ffprobe)\.exe$/, bin);
  requireFiles(ffRoot, ['LICENSE', 'README.txt'], 'ffmpeg');
  copyFileSync(path.join(ffRoot, 'LICENSE'), path.join(licenses, 'ffmpeg-LICENSE.txt'));
  copyFileSync(path.join(ffRoot, 'README.txt'), path.join(licenses, 'ffmpeg-BUILD-README.txt'));
  writeFileSync(
    path.join(licenses, 'ffmpeg-SOURCE.txt'),
    `ffmpeg.exe and ffprobe.exe: ${manifest.ffmpeg.url}\nFFmpeg source of this build: ${manifest.ffmpeg.source}\nBuild configuration and library versions: ffmpeg-BUILD-README.txt\nLicence: GPL-3.0 (ffmpeg-LICENSE.txt). See THIRD_PARTY_NOTICES.md in the resources folder.\n`,
  );

  // tsMuxeR: the command-line program only, with its licence files
  const ts = path.join(work, 'tsmuxer');
  unzip(await download(manifest.tsmuxer, cache), ts);
  requireFiles(ts, ['LICENSE', 'NOTICE'], 'tsMuxeR');
  copyFileSync(path.join(ts, 'tsMuxeR.exe'), path.join(bin, 'tsMuxeR.exe'));
  cpSync(ts, path.join(licenses, 'tsMuxeR'), { recursive: true, filter: (src) => !src.endsWith('.exe') });

  // whisper.cpp (CPU): whisper-cli.exe needs whisper.dll and the ggml DLLs (it picks the ggml-cpu-*.dll of the processor at run time)
  const wh = path.join(work, 'whisper');
  unzip(await download(manifest.whisper, cache), wh);
  copyMatching(path.join(wh, 'Release'), /^(whisper-cli\.exe|whisper\.dll|ggml.*\.dll)$/i, bin);

  // Piper: piper.exe looks for espeak-ng-data and its DLLs beside itself
  const pi = path.join(work, 'piper');
  unzip(await download(manifest.piper, cache), pi);
  cpSync(path.join(pi, 'piper'), bin, { recursive: true, filter: (src) => !src.endsWith('pkgconfig') });
  await fetchLicenses(root, ['whisper.cpp-LICENSE.txt', 'piper-LICENSE.txt', 'espeak-ng-COPYING.txt', 'onnxruntime-LICENSE.txt'], licenses, cache);

  // OpenBDAuth as its own program, with its licence files (upstream has no NOTICE file) and the one-line patch noted in MUNINN-CHANGES.txt
  const ob = path.join(work, 'openbdauth');
  unzip(await download(manifest.openbdauth, cache), ob);
  const obdaDir = path.join(bin, 'openbdauth');
  cpSync(path.join(ob, manifest.openbdauth.folder), obdaDir, { recursive: true });
  requireFiles(obdaDir, ['LICENSE', 'THIRD_PARTY_LICENSES.md', 'licenses'], 'OpenBDAuth');
  console.log(applyDemuxPatch(obdaDir) ? 'patched OpenBDAuth (--demux removed, MUNINN-CHANGES.txt written)' : 'OpenBDAuth already patched');
  requireFiles(obdaDir, ['MUNINN-CHANGES.txt'], 'OpenBDAuth');

  // Embeddable CPython + Pillow for it. The ._pth file replaces sys.path: site-packages and OpenBDAuth's own folder are added by hand.
  const pyDir = path.join(bin, 'python');
  unzip(await download(manifest.python, cache), pyDir);
  const tag = manifest.python.pythonVersion.replace('.', '');
  writeFileSync(path.join(pyDir, `python${tag}._pth`), [`python${tag}.zip`, '.', 'Lib/site-packages', '../openbdauth', 'import site', ''].join('\n'));
  const site = path.join(pyDir, 'Lib', 'site-packages');
  mkdirSync(site, { recursive: true });
  mkdirSync(work, { recursive: true });
  const requirements = path.join(work, 'pillow-requirements.txt');
  writeFileSync(requirements, `Pillow==${manifest.python.pillow} ${manifest.python.pillowSha256.map((h) => `--hash=sha256:${h}`).join(' ')}\n`);
  const host = process.platform === 'win32' ? 'python' : 'python3';
  sh(host, ['-m', 'pip', 'install', '--no-cache-dir', '--no-deps', '--require-hashes', '--only-binary=:all:', '--platform', 'win_amd64', '--python-version', manifest.python.pythonVersion, '--target', site, '-r', requirements], root);

  rmSync(work, { recursive: true, force: true });
  console.log(`Windows programs ready in ${bin}`);
}
