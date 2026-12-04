// Downloads the pinned Windows programs listed in scripts/win-deps.json (SHA-256 checked) and lays them out in app/bin/win-x64/ and the fonts folder
// of the stage. Nothing downloaded is ever committed (app/bin/*/ is ignored). Cached in out/dist/downloads between runs.
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { copyFileSync, cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';

function sh(cmd, args, cwd) {
  const r = spawnSync(cmd, args, { cwd, stdio: 'inherit' });
  if (r.status !== 0) {
    throw new Error(`${cmd} ${args.join(' ')} failed (${r.status})`);
  }
}

const sha256 = (file) => createHash('sha256').update(readFileSync(file)).digest('hex');

async function download(entry, cache, name) {
  mkdirSync(cache, { recursive: true });
  const file = path.join(cache, name ?? path.basename(new URL(entry.url).pathname));
  if (existsSync(file) && sha256(file) === entry.sha256) {
    return file;
  }
  console.log(`download ${entry.url}`);
  const res = await fetch(entry.url, { redirect: 'follow' });
  if (!res.ok) {
    throw new Error(`${entry.url}: HTTP ${res.status}`);
  }
  writeFileSync(file, Buffer.from(await res.arrayBuffer()));
  const got = sha256(file);
  if (got !== entry.sha256) {
    rmSync(file, { force: true });
    throw new Error(`${entry.url}: SHA-256 is ${got}, the manifest pins ${entry.sha256}`);
  }
  return file;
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

/** The one-word patch Muninn applies to OpenBDAuth so the tsMuxeR fork accepts its menu clips (idempotent; the server repeats it at run time). */
export function applyDemuxPatch(obdaDir) {
  const file = path.join(obdaDir, 'modules', 'menu_author.py');
  const text = readFileSync(file, 'utf8');
  const old = '--no-pcr-on-video-pid --new-audio-pes --demux --vbr';
  if (text.includes(old)) {
    writeFileSync(file, text.replace(old, '--no-pcr-on-video-pid --new-audio-pes --vbr'));
    return true;
  }
  return false;
}

/**
 * @param {string} root repository root
 * @param {string} stage out/dist/stage (the fonts go to stage/fonts)
 */
export async function fetchWindowsDeps(root, stage) {
  const manifest = JSON.parse(readFileSync(path.join(root, 'scripts', 'win-deps.json'), 'utf8'));
  const bin = path.join(root, 'app', 'bin', 'win-x64');
  const cache = path.join(root, 'out', 'dist', 'downloads');
  const work = path.join(root, 'out', 'dist', 'unpacked');
  rmSync(bin, { recursive: true, force: true });
  mkdirSync(bin, { recursive: true });
  writeFileSync(path.join(bin, '.gitkeep'), '');
  const licenses = path.join(bin, 'licenses');
  mkdirSync(licenses, { recursive: true });

  // ffmpeg + ffprobe
  const ff = path.join(work, 'ffmpeg');
  unzip(await download(manifest.ffmpeg, cache), ff);
  const ffRoot = path.join(ff, readdirSync(ff)[0]);
  copyMatching(path.join(ffRoot, 'bin'), /^(ffmpeg|ffprobe)\.exe$/, bin);
  copyFileSync(path.join(ffRoot, 'LICENSE.txt'), path.join(licenses, 'ffmpeg-LICENSE.txt'));

  // tsMuxeR
  const ts = path.join(work, 'tsmuxer');
  unzip(await download(manifest.tsmuxer, cache), ts);
  copyFileSync(path.join(ts, 'tsMuxeR.exe'), path.join(bin, 'tsMuxeR.exe'));
  cpSync(ts, path.join(licenses, 'tsMuxeR'), { recursive: true, filter: (src) => !src.endsWith('.exe') });

  // whisper.cpp (CPU): the executable and its DLLs sit together
  const wh = path.join(work, 'whisper');
  unzip(await download(manifest.whisper, cache), wh);
  copyMatching(path.join(wh, 'Release'), /^(whisper-cli\.exe|.*\.dll)$/i, bin);

  // Piper: piper.exe looks for espeak-ng-data and its DLLs beside itself
  const pi = path.join(work, 'piper');
  unzip(await download(manifest.piper, cache), pi);
  cpSync(path.join(pi, 'piper'), bin, { recursive: true });

  // OpenBDAuth as its own program, with its licence files unchanged
  const ob = path.join(work, 'openbdauth');
  unzip(await download(manifest.openbdauth, cache), ob);
  const obdaDir = path.join(bin, 'openbdauth');
  cpSync(path.join(ob, manifest.openbdauth.folder), obdaDir, { recursive: true });
  for (const f of ['LICENSE', 'NOTICE', 'THIRD_PARTY_LICENSES.md']) {
    if (!existsSync(path.join(obdaDir, f))) {
      console.warn(`warning: OpenBDAuth ${manifest.openbdauth.folder} has no ${f}`);
    }
  }
  console.log(applyDemuxPatch(obdaDir) ? 'patched OpenBDAuth (--demux removed)' : 'OpenBDAuth already patched');

  // Embeddable CPython + Pillow for it. The ._pth file replaces sys.path: site-packages and OpenBDAuth's own folder are added by hand.
  const pyDir = path.join(bin, 'python');
  unzip(await download(manifest.python, cache), pyDir);
  const tag = manifest.python.pythonVersion.replace('.', '');
  writeFileSync(path.join(pyDir, `python${tag}._pth`), [`python${tag}.zip`, '.', 'Lib/site-packages', '../openbdauth', 'import site', ''].join('\n'));
  const site = path.join(pyDir, 'Lib', 'site-packages');
  mkdirSync(site, { recursive: true });
  const host = process.platform === 'win32' ? ['python'] : ['python3'];
  sh(host[0], ['-m', 'pip', 'install', '--no-cache-dir', '--only-binary=:all:', '--platform', 'win_amd64', '--python-version', manifest.python.pythonVersion, '--target', site, `Pillow==${manifest.python.pillow}`], root);

  // Disc menu fonts
  const fonts = path.join(stage, 'fonts');
  mkdirSync(fonts, { recursive: true });
  copyFileSync(await download(manifest.fonts.regular, cache, 'NotoSans-Regular.ttf'), path.join(fonts, 'NotoSans-Regular.ttf'));
  copyFileSync(await download(manifest.fonts.bold, cache, 'NotoSans-Bold.ttf'), path.join(fonts, 'NotoSans-Bold.ttf'));
  rmSync(work, { recursive: true, force: true });
  console.log(`Windows programs ready in ${bin}`);
}
